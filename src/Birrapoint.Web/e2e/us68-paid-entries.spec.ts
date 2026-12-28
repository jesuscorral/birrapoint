import AxeBuilder from '@axe-core/playwright';
import { test, expect, Browser, Locator, Page } from '@playwright/test';
import { loginAsOrganizer, submitKeycloakLogin } from './support/auth';
import { BASE_URL } from './support/env';
import { createOrganizerUser, createUserWithoutRole, deleteUser } from './support/keycloak-admin';
import type { ProvisionedOrganizer } from './support/keycloak-admin';
import {
  createCompetition,
  defineCategory,
  goToWizardStep,
  WIZARD_STEPS,
} from './support/organizer-wizard';

// quickstart.md scenario 68 (US68-US71): a price per beer, paying for the beers and cancelling. The
// API runs with the simulated provider (e2e:stack selects it); Stripe is replaced in the browser.

const CATEGORY = 'Estilos clásicos';

// Registration days are calendar days in Spain.
function madridDay(offsetDays: number): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Madrid' }).format(
    new Date(Date.now() + offsetDays * 24 * 60 * 60 * 1000),
  );
}

async function expectNoA11yViolations(page: Page, label: string): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, `${label}: ${JSON.stringify(results.violations, null, 2)}`).toEqual(
    [],
  );
}

async function expectFitsTheScreen(page: Page): Promise<void> {
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= document.documentElement.clientWidth,
    ),
  ).toBe(true);
}

/** Saves the details step, already open, and gives the status of the answer. */
async function saveDetails(page: Page, id: string): Promise<number> {
  const [saved] = await Promise.all([
    page.waitForResponse(
      (response) =>
        response.request().method() === 'PUT' &&
        new URL(response.url()).pathname === `/api/v1/competitions/${id}`,
    ),
    page.getByRole('button', { name: 'Siguiente' }).click(),
  ]);
  return saved.status();
}

async function openDetails(page: Page, id: string): Promise<void> {
  await page.goto(`/organizer/competitions/${id}`);
  await goToWizardStep(page, id, WIZARD_STEPS.details);
}

const price = (page: Page): Locator => page.getByLabel('Precio por cerveza (€)');

async function fillBeer(page: Page, position: number, name: string, style: string): Promise<void> {
  const beer = page.getByRole('group', { name: `Cerveza ${position}`, exact: true });
  const textbox = (label: string) => beer.getByRole('textbox', { name: label, exact: true });
  await textbox('Nombre de la cerveza').fill(name);
  await beer
    .getByRole('combobox', { name: 'Categoría', exact: true })
    .selectOption({ label: CATEGORY });
  await beer.getByRole('combobox', { name: 'Estilo', exact: true }).selectOption(style);
  await textbox('Alcohol (% vol.)').fill('6,2');
}

async function inNewContext(browser: Browser, steps: (page: Page) => Promise<void>): Promise<void> {
  const context = await browser.newContext();
  try {
    await steps(await context.newPage());
  } finally {
    await context.close();
  }
}

async function replaceStripe(page: Page, link: () => string): Promise<void> {
  await page.route('https://payments.simulated.invalid/**', (route) =>
    route.fulfill({
      contentType: 'text/html',
      body: `<h1>Stripe</h1><a href="${BASE_URL}${link()}">Back</a>`,
    }),
  );
}

test.describe('US68-US71: paid entries', () => {
  let organizer: ProvisionedOrganizer;
  let brewer: { id: string; email: string; password: string };

  test.beforeAll(async () => {
    // An organizer of its own: once connected to Stripe, an account stays connected.
    organizer = await createOrganizerUser(`e2e-price-${crypto.randomUUID()}@example.test`);
    brewer = await createUserWithoutRole(`e2e-payer-${crypto.randomUUID()}@example.test`);
  });

  test.afterAll(async () => {
    for (const user of [organizer, brewer]) {
      if (user?.id) {
        await deleteUser(user.id);
      }
    }
  });

  test('sets a price, registers, comes back without paying, continues and cancels', async ({
    page,
    browser,
  }) => {
    test.setTimeout(240_000);
    const name = `E2E Paid ${Date.now()}-${crypto.randomUUID()}`;
    let id = '';
    let slug = '';

    await inNewContext(browser, async (setup) => {
      await replaceStripe(setup, () => '/organizer/payments?stripe=return');
      await loginAsOrganizer(setup, organizer.email, organizer.password);
      id = await createCompetition(setup, name);
      await defineCategory(setup, id, CATEGORY, ['21A', '20C']);

      // --- A price needs an account that can charge ---
      await openDetails(setup, id);
      await setup.getByLabel('Inicio de inscripciones').fill(madridDay(-30));
      await setup.getByLabel('Fin de inscripciones').fill(madridDay(30));
      await price(setup).fill('8,50');
      expect(await saveDetails(setup, id)).toBe(409);
      await expect(setup.getByRole('alert')).toContainText('cuenta de Stripe');
      await expectNoA11yViolations(setup, 'price refused');

      await setup.goto('/organizer/payments');
      await setup.getByRole('button', { name: 'Conectar con Stripe' }).click();
      await setup.waitForURL('https://payments.simulated.invalid/**');
      await setup.getByRole('link', { name: 'Back' }).click();
      await expect(setup.locator('.state')).toContainText('Lista para cobrar');

      await openDetails(setup, id);
      await setup.getByLabel('Inicio de inscripciones').fill(madridDay(-30));
      await setup.getByLabel('Fin de inscripciones').fill(madridDay(30));
      await price(setup).fill('8,50');
      expect(await saveDetails(setup, id)).toBe(200);

      await setup.goto('/organizer/dashboard');
      const row = setup.locator('li.competition-list-row').filter({ hasText: name });
      await row.getByRole('button', { name: 'Publicar', exact: true }).click();
      const dialog = setup.getByRole('alertdialog', { name: 'Confirm advance competition state' });
      await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
      await expect(row.locator('.badge')).toHaveText('Active');
      const href = await row.locator('a[href*="/concursos/"]').getAttribute('href');
      slug = new URL(href!, BASE_URL).pathname.split('/').pop()!;
    });

    // --- Two beers, on a phone ---
    let paymentId = '';
    await replaceStripe(page, () => `/brewer/payments/${paymentId}?checkout=cancel`);
    await page.setViewportSize({ width: 360, height: 740 });
    await page.goto(`/concursos/${slug}`);
    await expect(page.getByText(/^8,50\s€$/)).toBeVisible();
    await page.getByRole('button', { name: 'Inscribir cervezas' }).click();
    await submitKeycloakLogin(page, brewer.email, brewer.password);

    const pay = page.getByRole('button', { name: 'Continuar al pago', exact: true });
    // The first visit grants the role in Keycloak, which is slow on a stack that has just started.
    await expect(pay).toBeVisible({ timeout: 20_000 });
    await page.getByRole('textbox', { name: 'Nombre y apellidos', exact: true }).fill('Ana Gómez');
    await fillBeer(page, 1, 'Lúpulo Feroz', '21A');
    await page.getByRole('button', { name: 'Añadir otra cerveza' }).click();
    await fillBeer(page, 2, 'Noche Cerrada', '20C');
    await expect(page.getByRole('region', { name: 'Importe' })).toContainText(
      /2 × 8,50\s€ = 17,00\s€/,
    );
    await page.getByRole('checkbox', { name: 'He leído y acepto el texto de privacidad' }).check();
    await expectNoA11yViolations(page, 'registration form');
    await expectFitsTheScreen(page);

    await page.route('**/api/v1/competitions/by-slug/*/entries', async (route) => {
      const response = await route.fetch();
      paymentId = (await response.json()).payment.id;
      await route.fulfill({ response });
    });
    await pay.click();
    await page.waitForURL('https://payments.simulated.invalid/checkout/**');
    const checkout = page.url();

    // --- Back without paying ---
    await page.getByRole('link', { name: 'Back' }).click();
    const status = page.getByRole('status');
    await expect(status).toContainText('pendiente');
    await expect(page.getByText('Tus plazas se guardan hasta el')).toBeVisible();
    await expect(page.getByRole('listitem')).toHaveText(['Lúpulo Feroz', 'Noche Cerrada']);
    await expectNoA11yViolations(page, 'pending payment');
    await expectFitsTheScreen(page);

    // --- The price is fixed while the beers hold their places ---
    await inNewContext(browser, async (other) => {
      await loginAsOrganizer(other, organizer.email, organizer.password);
      await openDetails(other, id);
      await expect(price(other)).toHaveValue('8,50');
      await price(other).fill('9');
      expect(await saveDetails(other, id)).toBe(409);
      await expect(other.getByRole('alert')).toContainText('El precio no se puede cambiar');
    });

    // --- Continue from "Mis cervezas": the same page of Stripe ---
    await page.goto('/brewer/entries');
    await expect(page.getByText('Pendiente de pago')).toHaveCount(2);
    await expectNoA11yViolations(page, 'my beers');
    await expectFitsTheScreen(page);
    await page.getByRole('button', { name: 'Continuar al pago de Lúpulo Feroz' }).click();
    await page.waitForURL('https://payments.simulated.invalid/checkout/**');
    expect(page.url()).toBe(checkout);

    // --- Withdrawing one withdraws both ---
    await page.goto('/brewer/entries');
    await page.getByRole('button', { name: 'Retirar Noche Cerrada' }).click();
    const dialog = page.getByRole('alertdialog', { name: 'Retirar cervezas' });
    await expect(dialog).toContainText('Lúpulo Feroz');
    await expect(dialog).toContainText('Noche Cerrada');
    await expectNoA11yViolations(page, 'withdrawal');
    await expectFitsTheScreen(page);
    await dialog.getByRole('button', { name: 'Retirar cervezas' }).click();
    await expect(page.getByText('Estado: Retirada')).toHaveCount(2);

    await page.goto(`/brewer/payments/${paymentId}`);
    await expect(status).toContainText('Has retirado estas cervezas');
    await expectNoA11yViolations(page, 'cancelled payment');

    // --- Nobody holds a place now, so the price can change again ---
    await inNewContext(browser, async (other) => {
      await loginAsOrganizer(other, organizer.email, organizer.password);
      await openDetails(other, id);
      await price(other).fill('9');
      expect(await saveDetails(other, id)).toBe(200);
    });
  });
});

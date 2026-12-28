import AxeBuilder from '@axe-core/playwright';
import { test, expect, APIRequestContext, Browser, Page } from '@playwright/test';
import { captureBearerToken } from './support/api';
import { loginAsOrganizer, submitKeycloakLogin } from './support/auth';
import { API_BASE_URL, BASE_URL } from './support/env';
import { createOrganizerUser, createUserWithoutRole, deleteUser } from './support/keycloak-admin';
import type { ProvisionedOrganizer } from './support/keycloak-admin';
import {
  countMailpitMessagesTo,
  expectNoNewMailpitMessageTo,
  fetchMailpitMessageDetail,
  searchMailpitMessagesTo,
} from './support/mailpit';
import {
  createCompetition,
  defineCategory,
  goToWizardStep,
  WIZARD_STEPS,
} from './support/organizer-wizard';

// quickstart.md scenario 69 (US72-US74): the confirmation of a payment, and a charge whose beers can
// no longer be registered. The API runs with the simulated provider (e2e:stack selects it), which
// hands over the notification that Stripe would send.

const CATEGORY = 'Estilos clásicos';

// Registration days are calendar days in Spain.
function madridDay(offsetDays: number): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Madrid' }).format(
    new Date(Date.now() + offsetDays * 24 * 60 * 60 * 1000),
  );
}

async function expectAccessibleAndFitting(page: Page, label: string): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, `${label}: ${JSON.stringify(results.violations, null, 2)}`).toEqual(
    [],
  );
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= document.documentElement.clientWidth,
    ),
    `${label} fits the screen`,
  ).toBe(true);
}

async function fillBeer(page: Page, position: number, name: string): Promise<void> {
  const beer = page.getByRole('group', { name: `Cerveza ${position}`, exact: true });
  const textbox = (label: string) => beer.getByRole('textbox', { name: label, exact: true });
  await textbox('Nombre de la cerveza').fill(name);
  await beer
    .getByRole('combobox', { name: 'Categoría', exact: true })
    .selectOption({ label: CATEGORY });
  await beer.getByRole('combobox', { name: 'Estilo', exact: true }).selectOption('21A');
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

/** Every page of Stripe is replaced by one with a link back. */
async function replaceStripe(page: Page, link: () => string): Promise<void> {
  await page.route('https://payments.simulated.invalid/**', (route) =>
    route.fulfill({
      contentType: 'text/html',
      body: `<h1>Stripe</h1><a href="${BASE_URL}${link()}">Back</a>`,
    }),
  );
}

/** Pays the page and delivers the notification to the webhook as many times as asked. */
async function pay(request: APIRequestContext, checkoutUrl: string, deliveries = 1): Promise<void> {
  const checkoutId = new URL(checkoutUrl).pathname.split('/').pop()!;
  const simulated = await request.post(
    `${API_BASE_URL}/api/v1/simulated-payments/${checkoutId}/paid`,
  );
  expect(simulated.status()).toBe(200);
  const { payload, signature } = await simulated.json();
  for (let i = 0; i < deliveries; i++) {
    const delivered = await request.post(`${API_BASE_URL}/api/v1/webhooks/stripe`, {
      headers: { 'Stripe-Signature': signature, 'Content-Type': 'application/json' },
      data: Buffer.from(payload, 'utf8'),
    });
    expect(delivered.status()).toBe(200);
  }
}

test.describe('US72-US74: payment confirmation', () => {
  let organizer: ProvisionedOrganizer;
  let brewer: { id: string; email: string; password: string };

  test.beforeAll(async () => {
    // An organizer of its own: once connected to Stripe, an account stays connected.
    organizer = await createOrganizerUser(`e2e-charge-${crypto.randomUUID()}@example.test`);
    brewer = await createUserWithoutRole(`e2e-paid-${crypto.randomUUID()}@example.test`);
  });

  test.afterAll(async () => {
    for (const user of [organizer, brewer]) {
      if (user?.id) {
        await deleteUser(user.id);
      }
    }
  });

  test('confirms a payment by itself, and tells both sides of a charge without beers', async ({
    page,
    browser,
    request,
  }) => {
    test.setTimeout(240_000);
    const name = `E2E Confirmed ${Date.now()}-${crypto.randomUUID()}`;
    let id = '';
    let slug = '';
    let organizerToken = '';

    await inNewContext(browser, async (setup) => {
      await replaceStripe(setup, () => '/organizer/payments?stripe=return');
      await loginAsOrganizer(setup, organizer.email, organizer.password);
      await setup.goto('/organizer/payments');
      await setup.getByRole('button', { name: 'Conectar con Stripe' }).click();
      await setup.waitForURL('https://payments.simulated.invalid/**');
      await setup.getByRole('link', { name: 'Back' }).click();
      await expect(setup.locator('.state')).toContainText('Lista para cobrar');

      id = await createCompetition(setup, name);
      await defineCategory(setup, id, CATEGORY, ['21A']);
      await setup.goto(`/organizer/competitions/${id}`);
      await goToWizardStep(setup, id, WIZARD_STEPS.details);
      await setup.getByLabel('Inicio de inscripciones').fill(madridDay(-30));
      await setup.getByLabel('Fin de inscripciones').fill(madridDay(30));
      await setup.getByLabel('Precio por cerveza (€)').fill('8,50');
      const [saved] = await Promise.all([
        setup.waitForResponse(
          (response) =>
            response.request().method() === 'PUT' &&
            new URL(response.url()).pathname === `/api/v1/competitions/${id}`,
        ),
        setup.getByRole('button', { name: 'Siguiente' }).click(),
      ]);
      expect(saved.status()).toBe(200);

      organizerToken = await captureBearerToken(setup, () => setup.goto('/organizer/dashboard'));
      const row = setup.locator('li.competition-list-row').filter({ hasText: name });
      await row.getByRole('button', { name: 'Publicar', exact: true }).click();
      const dialog = setup.getByRole('alertdialog', { name: 'Confirm advance competition state' });
      await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
      await expect(row.locator('.badge')).toHaveText('Active');
      const href = await row.locator('a[href*="/concursos/"]').getAttribute('href');
      slug = new URL(href!, BASE_URL).pathname.split('/').pop()!;
    });

    // --- Two beers, on a phone, up to the page of Stripe ---
    let paymentId = '';
    await replaceStripe(page, () => `/brewer/payments/${paymentId}?checkout=success`);
    await page.route('**/api/v1/competitions/by-slug/*/entries', async (route) => {
      const response = await route.fetch();
      paymentId = (await response.json()).payment.id;
      await route.fulfill({ response });
    });
    await page.setViewportSize({ width: 360, height: 740 });
    await page.goto(`/concursos/${slug}`);
    await page.getByRole('button', { name: 'Inscribir cervezas' }).click();
    await submitKeycloakLogin(page, brewer.email, brewer.password);

    const toPayment = page.getByRole('button', { name: 'Continuar al pago', exact: true });
    const consent = page.getByRole('checkbox', {
      name: 'He leído y acepto el texto de privacidad',
    });
    // The first visit grants the role in Keycloak, which is slow on a stack that has just started.
    await expect(toPayment).toBeVisible({ timeout: 20_000 });
    await page.getByRole('textbox', { name: 'Nombre y apellidos', exact: true }).fill('Ana Gómez');
    await fillBeer(page, 1, 'Lúpulo Feroz');
    await page.getByRole('button', { name: 'Añadir otra cerveza' }).click();
    await fillBeer(page, 2, 'Noche Cerrada');
    await consent.check();
    await toPayment.click();
    await page.waitForURL('https://payments.simulated.invalid/checkout/**');
    const firstPage = page.url();

    // --- The open page shows the confirmation without reloading (SC-106) ---
    await page.getByRole('link', { name: 'Back' }).click();
    const status = page.getByRole('status');
    await expect(status).toContainText('Estamos esperando la confirmación');
    await pay(request, firstPage, 2);
    await expect(status).toContainText('Pago confirmado', { timeout: 5_000 });
    await expectAccessibleAndFitting(page, 'confirmed payment');

    await expect
      .poll(() => countMailpitMessagesTo(request, brewer.email), { timeout: 10_000 })
      .toBe(1);
    const [confirmation] = await searchMailpitMessagesTo(request, brewer.email);
    const confirmed = await fetchMailpitMessageDetail(request, confirmation.ID);
    expect(confirmed.Text).toContain('Lúpulo Feroz');
    expect(confirmed.Text).toContain('Noche Cerrada');

    // --- Withdrawing a paid beer warns about the money (FR-321) ---
    await page.goto('/brewer/entries');
    await expect(page.getByText('Estado: Inscrita')).toHaveCount(2);
    await page.getByRole('button', { name: 'Retirar Noche Cerrada' }).click();
    const dialog = page.getByRole('alertdialog', { name: 'Retirar cerveza' });
    await expect(dialog).toContainText('no se devuelve automáticamente');
    await expectAccessibleAndFitting(page, 'withdrawal of a paid beer');
    await dialog.getByRole('button', { name: 'Retirar cerveza' }).click();
    await expect(page.getByText('Estado: Retirada')).toHaveCount(1);

    // --- Another payment, whose charge arrives once the evaluation has started ---
    await page.goto(`/concursos/${slug}/cervezas`);
    await expect(toPayment).toBeVisible();
    await fillBeer(page, 1, 'Llega Tarde');
    await consent.check();
    await toPayment.click();
    await page.waitForURL('https://payments.simulated.invalid/checkout/**');
    const latePage = page.url();
    const started = await request.post(`${API_BASE_URL}/api/v1/competitions/${id}/state`, {
      headers: { Authorization: organizerToken },
      data: { target: 'InEvaluation' },
    });
    expect(started.status()).toBe(200);
    await page.getByRole('link', { name: 'Back' }).click();
    await expect(status).toContainText('Estamos esperando la confirmación');
    await pay(request, latePage, 2);

    await expect(status).toContainText('tiene que devolverte el dinero', { timeout: 5_000 });
    await expect(page.getByRole('link', { name: 'Volver a inscribir cervezas' })).toHaveCount(0);
    await expectAccessibleAndFitting(page, 'payment to be returned');
    await page.goto('/brewer/entries');
    await expect(page.getByText('Se cobró, pero no se ha inscrito')).toBeVisible();
    await expectAccessibleAndFitting(page, 'my beers');

    // --- One email to each side (FR-319) ---
    await expect
      .poll(() => countMailpitMessagesTo(request, organizer.email), { timeout: 10_000 })
      .toBe(1);
    await expect
      .poll(() => countMailpitMessagesTo(request, brewer.email), { timeout: 10_000 })
      .toBe(2);
    const [notice] = await searchMailpitMessagesTo(request, organizer.email);
    const toReturn = await fetchMailpitMessageDetail(request, notice.ID);
    expect(toReturn.Text).toContain('Llega Tarde');
    expect(toReturn.Text).toContain('8,50 €');
    expect(toReturn.Text).toContain('pi_sim_');
    await expectNoNewMailpitMessageTo(request, organizer.email, 'only one notice', 1);
  });
});

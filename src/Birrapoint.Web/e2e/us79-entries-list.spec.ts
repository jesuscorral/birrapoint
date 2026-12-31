import AxeBuilder from '@axe-core/playwright';
// Test-only dependency, also used to read the results archive: an .xlsx file is a ZIP.
import AdmZip from 'adm-zip';
import { test, expect, APIRequestContext, Browser, Page } from '@playwright/test';
import { captureBearerToken } from './support/api';
import { loginAsOrganizer, submitKeycloakLogin } from './support/auth';
import { brewersLink, openBeersStep } from './support/brewers';
import { API_BASE_URL } from './support/env';
import { publishWithOpenRegistration } from './support/judges';
import { createOrganizerUser, createUserWithoutRole, deleteUser } from './support/keycloak-admin';
import { blindCodesByStyle, createCompetition, defineCategory } from './support/organizer-wizard';

// quickstart.md scenario 79 (US79, US80): the organizer sees who has paid and who withdrew, and
// exports it. The API runs with the simulated payment provider (e2e:stack selects it).

const CATEGORY = 'Estilos clásicos';

type User = { id: string; email: string; password: string };

async function assertNoA11yViolations(page: Page): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, JSON.stringify(results.violations, null, 2)).toEqual([]);
}

/** Leaves the organizer able to charge, and the draft with a price per beer. */
async function setPrice(page: Page, competitionId: string): Promise<void> {
  const headers = {
    Authorization: await captureBearerToken(page, () => page.goto('/organizer/dashboard')),
  };
  for (const action of ['onboarding', 'refresh']) {
    const answer = await page.request.post(`${API_BASE_URL}/api/v1/me/organizer/stripe/${action}`, {
      headers,
    });
    expect(answer.status()).toBe(200);
  }
  const url = `${API_BASE_URL}/api/v1/competitions/${competitionId}`;
  const detail = await (await page.request.get(url, { headers })).json();
  const saved = await page.request.put(url, {
    headers,
    data: { ...detail, pricePerBeerCents: 850 },
  });
  expect(saved.status()).toBe(200);
}

/** Registers one beer per style, up to the page where it is paid, and gives its address. */
async function registerUpToPayment(
  page: Page,
  url: string,
  brewer: User,
  fullName: string,
  beers: { name: string; style: string }[],
): Promise<string> {
  await page.route('https://payments.simulated.invalid/**', (route) =>
    route.fulfill({ contentType: 'text/html', body: '<h1>Stripe</h1>' }),
  );
  await page.goto(url);
  await page.getByRole('button', { name: 'Inscribir cervezas' }).click();
  await submitKeycloakLogin(page, brewer.email, brewer.password);
  const toPayment = page.getByRole('button', { name: 'Continuar al pago', exact: true });
  // The first visit grants the role in Keycloak, which is slow on a stack that has just started.
  await expect(toPayment).toBeVisible({ timeout: 20_000 });
  await page.getByRole('textbox', { name: 'Nombre y apellidos', exact: true }).fill(fullName);
  for (const [index, beer] of beers.entries()) {
    if (index > 0) {
      await page.getByRole('button', { name: 'Añadir otra cerveza' }).click();
    }
    const group = page.getByRole('group', { name: `Cerveza ${index + 1}`, exact: true });
    await group.getByRole('textbox', { name: 'Nombre de la cerveza', exact: true }).fill(beer.name);
    await group
      .getByRole('combobox', { name: 'Categoría', exact: true })
      .selectOption({ label: CATEGORY });
    await group.getByRole('combobox', { name: 'Estilo', exact: true }).selectOption(beer.style);
    await group.getByRole('textbox', { name: 'Alcohol (% vol.)', exact: true }).fill('6,2');
  }
  await page.getByRole('checkbox', { name: 'He leído y acepto el texto de privacidad' }).check();
  await toPayment.click();
  await page.waitForURL('https://payments.simulated.invalid/checkout/**');
  return page.url();
}

async function confirmPayment(request: APIRequestContext, checkoutUrl: string): Promise<void> {
  const checkoutId = new URL(checkoutUrl).pathname.split('/').pop()!;
  const simulated = await request.post(
    `${API_BASE_URL}/api/v1/simulated-payments/${checkoutId}/paid`,
  );
  const { payload, signature } = await simulated.json();
  const delivered = await request.post(`${API_BASE_URL}/api/v1/webhooks/stripe`, {
    headers: { 'Stripe-Signature': signature, 'Content-Type': 'application/json' },
    data: Buffer.from(payload, 'utf8'),
  });
  expect(delivered.status()).toBe(200);
}

async function inNewContext(browser: Browser, steps: (page: Page) => Promise<void>): Promise<void> {
  const context = await browser.newContext();
  try {
    await steps(await context.newPage());
  } finally {
    await context.close();
  }
}

test.describe('US79, US80 — entries with their payment, and the file', () => {
  const users: User[] = [];

  test.afterAll(async () => {
    for (const user of users) {
      await deleteUser(user.id);
    }
  });

  test('the organizer tells paid, unpaid and withdrawn beers apart, and exports them all', async ({
    page,
    browser,
    request,
  }) => {
    test.setTimeout(180_000);
    // An organizer of its own: once connected to Stripe, an account stays connected.
    const organizer = await createOrganizerUser(`us79-org-${crypto.randomUUID()}@example.test`);
    users.push(organizer);
    const ana = await createUserWithoutRole(`us79-ana-${crypto.randomUUID()}@example.test`);
    users.push(ana);
    const luis = await createUserWithoutRole(`us79-luis-${crypto.randomUUID()}@example.test`);
    users.push(luis);

    await loginAsOrganizer(page, organizer.email, organizer.password);
    const id = await createCompetition(page, `E2E Entries ${crypto.randomUUID()}`);
    await defineCategory(page, id, CATEGORY, ['21A', '20C']);
    await setPrice(page, id);
    await publishWithOpenRegistration(page, id);
    await openBeersStep(page, id);
    const url = (await brewersLink(page).innerText()).trim();

    // --- Ana pays two beers and withdraws one; Luis does not pay ---
    await inNewContext(browser, async (brewer) => {
      const checkout = await registerUpToPayment(brewer, url, ana, 'Ana Gómez', [
        { name: 'Lúpulo Feroz', style: '21A' },
        { name: 'Noche Cerrada', style: '20C' },
      ]);
      await confirmPayment(request, checkout);
      await brewer.goto('/brewer/entries');
      await brewer.getByRole('button', { name: 'Retirar Noche Cerrada' }).click();
      await brewer
        .getByRole('alertdialog', { name: 'Retirar cerveza' })
        .getByRole('button', { name: 'Retirar cerveza' })
        .click();
      await expect(brewer.getByText('Estado: Retirada')).toHaveCount(1);
    });
    await inNewContext(browser, async (brewer) => {
      await registerUpToPayment(brewer, url, luis, 'Luis Ruiz', [
        { name: 'Sin Pagar', style: '21A' },
      ]);
    });

    // --- Every beer is listed; only the registered one counts ---
    await openBeersStep(page, id);
    await expect(page.getByRole('heading', { name: 'Cervezas inscritas (1)' })).toBeVisible();
    const row = (beer: string) => page.getByRole('row').filter({ hasText: beer });
    const cell = (beer: string, name: string) => row(beer).getByRole('cell', { name, exact: true });
    await expect(row('Lúpulo Feroz')).toContainText(ana.email);
    await expect(cell('Lúpulo Feroz', 'Inscrita')).toBeVisible();
    await expect(cell('Lúpulo Feroz', 'Pagado')).toBeVisible();
    await expect(cell('Noche Cerrada', 'Retirada')).toBeVisible();
    await expect(cell('Noche Cerrada', 'Pagado')).toBeVisible();
    await expect(row('Sin Pagar')).toContainText('Luis Ruiz');
    await expect(cell('Sin Pagar', 'Pendiente de pago')).toBeVisible();
    await expect(cell('Sin Pagar', 'Pendiente')).toBeVisible();
    await assertNoA11yViolations(page);

    // --- The filters combine and can be cleared ---
    const count = page.getByRole('status').filter({ hasText: 'Se muestran' });
    await page.getByLabel('Pago', { exact: true }).selectOption('Pagado');
    await expect(count).toHaveText('Se muestran 2 de 3 cervezas.');
    await page.getByLabel('Buscar', { exact: true }).fill('lupulo');
    await expect(count).toHaveText('Se muestran 1 de 3 cervezas.');
    await expect(row('Lúpulo Feroz')).toBeVisible();
    await page.getByLabel('Buscar', { exact: true }).fill('luis');
    await expect(page.getByText('Ninguna cerveza cumple los filtros')).toBeVisible();
    await assertNoA11yViolations(page);

    // --- The file has every beer, whatever the filters ---
    const [download] = await Promise.all([
      page.waitForEvent('download'),
      page.getByRole('button', { name: 'Descargar todas en Excel' }).click(),
    ]);
    expect(download.suggestedFilename()).toBe('inscripciones.xlsx');
    const texts = new AdmZip(await download.path()).readAsText('xl/sharedStrings.xml');
    for (const text of ['Lúpulo Feroz', 'Noche Cerrada', 'Sin Pagar', ana.email, luis.email]) {
      expect(texts).toContain(text);
    }

    await page.getByRole('button', { name: 'Quitar filtros' }).click();
    await expect(count).toHaveText('Se muestran 3 de 3 cervezas.');

    // --- The table board is offered only the registered one ---
    const registered = [...(await blindCodesByStyle(page, id)).values()].flat();
    expect(registered).toHaveLength(1);
    await page.goto(`/organizer/competitions/${id}/tables`);
    const beers = page.getByRole('button', { name: /^Cerveza .* — ver detalles$/ });
    await expect(beers).toHaveCount(1);
    await expect(beers).toHaveAccessibleName(`Cerveza ${registered[0]} — ver detalles`);
  });
});

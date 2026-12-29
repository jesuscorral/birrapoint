import { test, expect, APIRequestContext, Browser, Locator, Page } from '@playwright/test';
import { loginAsOrganizer } from './support/auth';
import { addTable, dropBeerOnTable, pointerDrag } from './support/board';
import { API_BASE_URL, BASE_URL } from './support/env';
import { acceptApplication, openJudgesStep, publishWithOpenRegistration } from './support/judges';
import { createOrganizerUser, deleteUser, deleteUserByEmail } from './support/keycloak-admin';
import type { ProvisionedOrganizer } from './support/keycloak-admin';
import {
  blindCodesByStyle,
  createCompetition,
  defineCategory,
  goToWizardStep,
  judgeSeat,
  WIZARD_STEPS,
} from './support/organizer-wizard';

// quickstart.md scenario J1: a competition with a price from its publication to the evaluation,
// with accounts created on the way. The specs of each story own the details of every step; this one
// proves that the steps fit together. The API runs with the simulated provider (e2e:stack selects
// it); Stripe is replaced in the browser.

const CATEGORY = 'Estilos clásicos';
const JUDGE = { firstName: 'Julia', lastName: 'Catadora' };

const SECTIONS = [
  { legend: 'Aroma', score: 10, comment: 'Citrus and pine hop aroma, moderate intensity.' },
  { legend: 'Apariencia', score: 2, comment: 'Deep golden, persistent white head, brilliant.' },
  { legend: 'Sabor', score: 15, comment: 'Balanced malt backbone with resinous hop finish.' },
  { legend: 'Sensación en boca', score: 4, comment: 'Medium body, lively carbonation, dry.' },
  { legend: 'Impresión general', score: 8, comment: 'A clean, well-executed example of it.' },
];

/** Every page of Stripe is replaced by one with a link back. */
async function replaceStripe(page: Page, link: () => string): Promise<void> {
  await page.route('https://payments.simulated.invalid/**', (route) =>
    route.fulfill({
      contentType: 'text/html',
      body: `<h1>Stripe</h1><a href="${BASE_URL}${link()}">Back</a>`,
    }),
  );
}

/** Pays the page and delivers to the webhook the notification that Stripe would send. */
async function pay(request: APIRequestContext, checkoutUrl: string): Promise<void> {
  const checkoutId = new URL(checkoutUrl).pathname.split('/').pop()!;
  const simulated = await request.post(
    `${API_BASE_URL}/api/v1/simulated-payments/${checkoutId}/paid`,
  );
  expect(simulated.status()).toBe(200);
  const { payload, signature } = await simulated.json();
  const delivered = await request.post(`${API_BASE_URL}/api/v1/webhooks/stripe`, {
    headers: { 'Stripe-Signature': signature, 'Content-Type': 'application/json' },
    data: Buffer.from(payload, 'utf8'),
  });
  expect(delivered.status()).toBe(200);
}

/** Presses a button of the public page and creates the account on the way. */
async function signUpFrom(
  page: Page,
  competitionPath: string,
  button: string,
  person: { firstName: string; lastName: string; email: string },
): Promise<void> {
  const password = `Journey-${crypto.randomUUID()}`;
  await page.goto(competitionPath);
  await page.getByRole('button', { name: button }).click();
  await page.locator('a[href*="/login-actions/registration"]').click();
  const form = page.locator('#kc-register-form');
  await form.locator('input[name="firstName"]').fill(person.firstName);
  await form.locator('input[name="lastName"]').fill(person.lastName);
  await form.locator('input[name="email"]').fill(person.email);
  await form.locator('input[name="password"]').fill(password);
  await form.locator('input[name="password-confirm"]').fill(password);
  await form.locator('input[name="acceptTerms"]').check();
  await form.locator('input[type="submit"]').click();
}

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

/** Everything the API sends to the page from now on: responses and realtime messages. */
function recordReceived(page: Page): () => Promise<{ path: string; body: string }[]> {
  const received: Promise<{ path: string; body: string }>[] = [];
  page.on('response', (response) => {
    if (response.url().startsWith(API_BASE_URL) && response.request().method() !== 'OPTIONS') {
      const path = new URL(response.url()).pathname;
      received.push(
        response.text().then(
          (body) => ({ path, body }),
          // The body of a request that a navigation cancelled cannot be read.
          () => ({ path, body: '' }),
        ),
      );
    }
  });
  page.on('websocket', (socket) => {
    if (new URL(socket.url()).host === new URL(API_BASE_URL).host) {
      const path = new URL(socket.url()).pathname;
      socket.on('framereceived', ({ payload }) => {
        received.push(Promise.resolve({ path, body: payload.toString() }));
      });
    }
  });
  return () => Promise.all(received);
}

async function evaluateNextSample(page: Page, tableId: string): Promise<string> {
  await page.locator('a.evaluate-action').click();
  await page.waitForURL(/\/judge\/tables\/[0-9a-fA-F-]+\/samples\/[0-9a-fA-F-]+$/);
  const blindCode = (await page.locator('h1').innerText()).trim();
  for (const section of SECTIONS) {
    await page.getByRole('button', { name: section.legend }).click();
    const fieldset = page
      .locator('fieldset.evaluation-section')
      .filter({ has: page.locator('legend', { hasText: section.legend }) });
    await fieldset.getByLabel('Puntuación').fill(String(section.score));
    await fieldset.getByLabel('Comentario').fill(section.comment);
  }
  await page.getByRole('button', { name: 'Resumen' }).click();
  const [submitted] = await Promise.all([
    page.waitForResponse(
      (response) =>
        response.request().method() === 'POST' &&
        new URL(response.url()).pathname === `/api/v1/me/tables/${tableId}/evaluations`,
    ),
    page.getByRole('button', { name: 'Enviar evaluación' }).click(),
  ]);
  expect(submitted.status()).toBe(201);
  await page.waitForURL(`**/judge/tables/${tableId}`);
  return blindCode;
}

async function newPage(browser: Browser): Promise<Page> {
  return (await browser.newContext()).newPage();
}

const dashboardRow = (page: Page, name: string): Locator =>
  page.locator('li.competition-list-row').filter({ hasText: name });

test.describe('A competition with a price, from its publication to the evaluation', () => {
  const run = crypto.randomUUID();
  const judgeEmail = `journey-judge-${run}@example.test`;
  // Values that appear nowhere else, so finding one in what the judge receives is a leak.
  const brewer = {
    firstName: 'Nicanor',
    lastName: `Lupulez${run.slice(0, 8)}`,
    email: `journey-brewer-${run}@example.test`,
  };
  const beers = [
    { name: `Feroz ${run.slice(0, 8)}`, style: '21A' },
    { name: `Cerrada ${run.slice(0, 8)}`, style: '1A' },
  ];
  let organizer: ProvisionedOrganizer;

  test.beforeAll(async () => {
    // An organizer of its own: once connected to Stripe, an account stays connected.
    organizer = await createOrganizerUser(`journey-organizer-${run}@example.test`);
  });

  test.afterAll(async () => {
    if (organizer?.id) {
      await deleteUser(organizer.id);
    }
    await deleteUserByEmail(judgeEmail);
    await deleteUserByEmail(brewer.email);
  });

  test('a new judge evaluates the paid beers of a new brewer without learning whose they are', async ({
    page,
    browser,
    request,
  }) => {
    test.setTimeout(240_000);
    const name = `E2E Journey ${run}`;
    const judgePage = await newPage(browser);
    const brewerPage = await newPage(browser);

    try {
      // --- The organizer connects Stripe, sets a price and publishes ---
      await replaceStripe(page, () => '/organizer/payments?stripe=return');
      await loginAsOrganizer(page, organizer.email, organizer.password);
      await page.goto('/organizer/payments');
      await page.getByRole('button', { name: 'Conectar con Stripe' }).click();
      await page.waitForURL('https://payments.simulated.invalid/**');
      await page.getByRole('link', { name: 'Back' }).click();
      await expect(page.locator('.state')).toContainText('Lista para cobrar');

      const id = await createCompetition(page, name);
      await defineCategory(
        page,
        id,
        CATEGORY,
        beers.map((beer) => beer.style),
      );
      await page.goto(`/organizer/competitions/${id}`);
      await goToWizardStep(page, id, WIZARD_STEPS.details);
      await page.getByLabel('Precio por cerveza (€)').fill('8,50');
      const [priced] = await Promise.all([
        page.waitForResponse(
          (response) =>
            response.request().method() === 'PUT' &&
            new URL(response.url()).pathname === `/api/v1/competitions/${id}`,
        ),
        page.getByRole('button', { name: 'Siguiente' }).click(),
      ]);
      expect(priced.status()).toBe(200);
      await publishWithOpenRegistration(page, id);
      const publicUrl = await dashboardRow(page, name)
        .locator('a[href*="/concursos/"]')
        .getAttribute('href');
      const competitionPath = new URL(publicUrl!, BASE_URL).pathname;

      // --- A new judge applies from the public page and is accepted ---
      await signUpFrom(judgePage, competitionPath, 'Inscribirme como juez', {
        ...JUDGE,
        email: judgeEmail,
      });
      // The first visit grants the role in Keycloak, which is slow on a stack that has just started.
      const apply = judgePage.getByRole('button', { name: 'Enviar solicitud' });
      await expect(apply).toBeVisible({ timeout: 20_000 });
      await apply.click();
      await expect(judgePage.getByRole('region', { name: 'Tu solicitud' })).toContainText(
        'Estado: Pendiente',
      );
      await openJudgesStep(page, id);
      await acceptApplication(page, judgeEmail);

      // --- A new brewer registers two beers and pays them ---
      let paymentId = '';
      await replaceStripe(brewerPage, () => `/brewer/payments/${paymentId}?checkout=success`);
      await brewerPage.route('**/api/v1/competitions/by-slug/*/entries', async (route) => {
        const response = await route.fetch();
        paymentId = (await response.json()).payment.id;
        await route.fulfill({ response });
      });
      await signUpFrom(brewerPage, competitionPath, 'Inscribir cervezas', brewer);
      const toPayment = brewerPage.getByRole('button', { name: 'Continuar al pago', exact: true });
      await expect(toPayment).toBeVisible({ timeout: 20_000 });
      await brewerPage
        .getByRole('textbox', { name: 'Nombre y apellidos', exact: true })
        .fill(`${brewer.firstName} ${brewer.lastName}`);
      await fillBeer(brewerPage, 1, beers[0].name, beers[0].style);
      await brewerPage.getByRole('button', { name: 'Añadir otra cerveza' }).click();
      await fillBeer(brewerPage, 2, beers[1].name, beers[1].style);
      await brewerPage
        .getByRole('checkbox', { name: 'He leído y acepto el texto de privacidad' })
        .check();
      await toPayment.click();
      await brewerPage.waitForURL('https://payments.simulated.invalid/checkout/**');
      const checkoutUrl = brewerPage.url();
      await brewerPage.getByRole('link', { name: 'Back' }).click();
      const paymentStatus = brewerPage.getByRole('status');
      await expect(paymentStatus).toContainText('Estamos esperando la confirmación');
      await pay(request, checkoutUrl);
      await expect(paymentStatus).toContainText('Pago confirmado', { timeout: 10_000 });

      // --- The organizer seats the judge with both beers and starts the evaluation ---
      const byStyle = await blindCodesByStyle(page, id);
      const blindCodes = beers.map((beer) => byStyle.get(beer.style)?.[0] ?? '');
      expect(blindCodes.every(Boolean), 'both paid beers are registered').toBe(true);

      await page.goto(`/organizer/competitions/${id}/tables`);
      await addTable(page, 'Mesa 1');
      const table = page
        .locator('article.mesa-card')
        .filter({ has: page.getByRole('heading', { level: 3, name: 'Mesa 1', exact: true }) });
      await expect(table).toHaveAttribute('data-table-id', /.+/);
      const tableId = (await table.getAttribute('data-table-id'))!;
      for (const blindCode of blindCodes) {
        await dropBeerOnTable(page, blindCode, page.locator(`#beers-${tableId}`));
      }
      const judgeName = `${JUDGE.firstName} ${JUDGE.lastName}`;
      const seats = page.locator(`#judges-${tableId}`);
      await pointerDrag(page, judgeSeat(page, judgeName), seats);
      await expect(judgeSeat(seats, judgeName)).toBeVisible();

      await page.goto('/organizer/dashboard');
      const row = dashboardRow(page, name);
      await row.getByRole('button', { name: 'Start evaluation', exact: true }).click();
      await page
        .getByRole('alertdialog', { name: 'Confirm advance competition state' })
        .getByRole('button', { name: 'Confirm', exact: true })
        .click();
      await expect(row.locator('.badge')).toHaveText('InEvaluation');

      // --- The judge evaluates both beers ---
      const received = recordReceived(judgePage);
      await judgePage.goto('/judge/tables');
      await judgePage.getByRole('link', { name: /Mesa 1/ }).click();
      await expect(judgePage.locator('li.sample-row')).toHaveCount(2);
      await judgePage.getByRole('button', { name: 'Fijar orden' }).click();
      await judgePage
        .getByRole('alertdialog', { name: 'Confirmar fijar orden' })
        .getByRole('button', { name: 'Confirmar fijar orden' })
        .click();
      await expect(judgePage.locator('p.order-status--fixed')).toBeVisible();

      const first = await evaluateNextSample(judgePage, tableId);
      const second = await evaluateNextSample(judgePage, tableId);
      expect([first, second].sort()).toEqual([...blindCodes].sort());
      await expect(judgePage.locator('li.sample-row .badge--done')).toHaveCount(2);

      // --- Nothing the judge received says whose the beers are (BR-01) ---
      const messages = await received();
      const samples = messages.filter(
        ({ path }) => path === `/api/v1/me/tables/${tableId}/samples`,
      );
      expect(samples.some(({ body }) => blindCodes.every((code) => body.includes(code)))).toBe(
        true,
      );
      expect(
        messages.some(({ path, body }) => path.includes('/hubs/') && body.includes(tableId)),
        'realtime messages were recorded',
      ).toBe(true);
      const identity = [brewer.lastName, brewer.email, ...beers.map((beer) => beer.name)];
      const leaks = messages.filter(({ body }) => identity.some((value) => body.includes(value)));
      expect(leaks.map(({ path }) => path)).toEqual([]);
    } finally {
      await judgePage.context().close();
      await brewerPage.context().close();
    }
  });
});

import AxeBuilder from '@axe-core/playwright';
import { test, expect, Browser, Locator, Page } from '@playwright/test';
import { loginAsOrganizer, submitKeycloakLogin } from './support/auth';
import { addTable, dropBeerOnTable, pointerDrag } from './support/board';
import { API_BASE_URL, BASE_URL } from './support/env';
import { createUserWithoutRole, deleteUser, grantRealmRole } from './support/keycloak-admin';
import {
  countMailpitMessagesTo,
  fetchMailpitMessageDetail,
  waitForMailpitMessageTo,
} from './support/mailpit';
import {
  blindCodesByStyle,
  createCompetition,
  defineCategory,
  goToWizardStep,
  judgeSeat,
  WIZARD_STEPS,
} from './support/organizer-wizard';

// quickstart.md scenario 57 (US57-US59): a brewer registers their own beers from the public page.

const CATEGORY = 'Estilos clásicos';

// Registration days are calendar days in Spain.
function madridDay(offsetDays: number): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Madrid' }).format(
    new Date(Date.now() + offsetDays * 24 * 60 * 60 * 1000),
  );
}

async function publishOpenCompetition(
  page: Page,
  entryLimit?: number,
): Promise<{ id: string; slug: string }> {
  const name = `E2E Entries ${Date.now()}-${crypto.randomUUID()}`;
  const id = await createCompetition(page, name);
  await defineCategory(page, id, CATEGORY, ['21A', '20C']);

  await page.goto(`/organizer/competitions/${id}`);
  await goToWizardStep(page, id, WIZARD_STEPS.details);
  await page.getByLabel('Inicio de inscripciones').fill(madridDay(-30));
  await page.getByLabel('Fin de inscripciones').fill(madridDay(30));
  if (entryLimit !== undefined) {
    await page.getByLabel('Límite de inscripciones').fill(String(entryLimit));
  }
  const [saved] = await Promise.all([
    page.waitForResponse(
      (response) =>
        response.request().method() === 'PUT' &&
        new URL(response.url()).pathname === `/api/v1/competitions/${id}`,
    ),
    page.getByRole('button', { name: 'Siguiente' }).click(),
  ]);
  expect(saved.status()).toBe(200);

  await page.goto('/organizer/dashboard');
  const row = page.locator('li.competition-list-row').filter({ hasText: name });
  await row.getByRole('button', { name: 'Publicar', exact: true }).click();
  const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
  await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
  await expect(row.locator('.badge')).toHaveText('Active');

  const href = await row.locator('a[href*="/concursos/"]').getAttribute('href');
  return { id, slug: new URL(href!, BASE_URL).pathname.split('/').pop()! };
}

function textbox(scope: Page | Locator, name: string): Locator {
  return scope.getByRole('textbox', { name, exact: true });
}

function beerGroup(page: Page, position: number): Locator {
  return page.getByRole('group', { name: `Cerveza ${position}`, exact: true });
}

async function fillBeer(beer: Locator, name: string, style: string): Promise<void> {
  await textbox(beer, 'Nombre de la cerveza').fill(name);
  await beer
    .getByRole('combobox', { name: 'Categoría', exact: true })
    .selectOption({ label: CATEGORY });
  await beer.getByRole('combobox', { name: 'Estilo', exact: true }).selectOption(style);
  await textbox(beer, 'Alcohol (% vol.)').fill('6,2');
}

const consent = (page: Page): Locator =>
  page.getByRole('checkbox', { name: 'He leído y acepto el texto de privacidad' });

const sendButton = (page: Page): Locator =>
  page.getByRole('button', { name: 'Enviar inscripción' });

const registeredHeading = (page: Page): Locator =>
  page.getByRole('heading', { name: 'Cervezas registradas' });

async function assertNoA11yViolations(page: Page): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, JSON.stringify(results.violations, null, 2)).toEqual([]);
}

async function inNewContext(browser: Browser, steps: (page: Page) => Promise<void>): Promise<void> {
  const context = await browser.newContext();
  try {
    await steps(await context.newPage());
  } finally {
    await context.close();
  }
}

test.describe('US57-US59 — a brewer registers beers', () => {
  let account: { id: string; email: string; password: string };

  test.beforeAll(async () => {
    account = await createUserWithoutRole(`brewer-${crypto.randomUUID()}@birrapoint.local`);
    // The same person also judges (US59).
    await grantRealmRole(account.id, 'JUDGE');
  });

  test.afterAll(async () => {
    if (account?.id) {
      await deleteUser(account.id);
    }
  });

  test('registers beers, finds the details again and is kept away from them as a judge', async ({
    page,
    browser,
  }) => {
    test.setTimeout(240_000);
    let first = { id: '', slug: '' };
    let second = { id: '', slug: '' };

    await inNewContext(browser, async (organizer) => {
      await loginAsOrganizer(organizer);
      first = await publishOpenCompetition(organizer);
      second = await publishOpenCompetition(organizer, 2);
    });

    // --- Two beers, one with a collaborator, on a phone ---
    await page.setViewportSize({ width: 360, height: 740 });
    await page.goto(`/concursos/${first.slug}`);
    await page.getByRole('button', { name: 'Inscribir cervezas' }).click();
    await submitKeycloakLogin(page, account.email, account.password);
    await expect(
      page.getByRole('heading', { level: 1, name: 'Inscripción de cervezas' }),
    ).toBeVisible();
    await expect(sendButton(page)).toBeVisible();

    // Nothing is sent with data missing: each problem is next to its field, and the rest is kept.
    await textbox(page, 'Nombre y apellidos').fill('Ana Gómez');
    await sendButton(page).click();
    await expect(textbox(beerGroup(page, 1), 'Nombre de la cerveza')).toHaveAttribute(
      'aria-invalid',
      'true',
    );
    await expect(consent(page)).toHaveAttribute('aria-invalid', 'true');
    await expect(textbox(page, 'Nombre y apellidos')).toHaveValue('Ana Gómez');
    await assertNoA11yViolations(page);

    await textbox(page, 'Número de socio ACCE').fill('1423');
    await page.getByLabel('Fecha de nacimiento').fill('1988-03-09');
    await textbox(page, 'Teléfono').fill('600111222');
    await fillBeer(beerGroup(page, 1), 'Lúpulo Feroz', '21A');
    // Only the styles of the category are offered, besides the empty choice.
    await expect(
      beerGroup(page, 1).getByRole('combobox', { name: 'Estilo' }).locator('option'),
    ).toHaveText([/Elige/, /20C|21A/, /20C|21A/]);
    await beerGroup(page, 1).getByText('Datos opcionales').click();
    await textbox(beerGroup(page, 1), 'Correos de colaboradores').fill('colega@brew.example');

    await page.getByRole('button', { name: 'Añadir otra cerveza' }).click();
    await fillBeer(beerGroup(page, 2), 'Noche Cerrada', '20C');
    await consent(page).check();
    expect(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= document.documentElement.clientWidth,
      ),
    ).toBe(true);

    // --- The answer is lost and the form is sent again: the beers are registered once ---
    const entriesUrl = `${API_BASE_URL}/api/v1/competitions/by-slug/${first.slug}/entries`;
    let lostAnswer = '';
    await page.route(
      entriesUrl,
      async (route) => {
        const response = await route.fetch();
        lostAnswer = await response.text();
        await route.abort('connectionfailed');
      },
      { times: 1 },
    );
    await sendButton(page).click();
    await expect(page.getByRole('alert')).toContainText('No se ha podido enviar');
    await expect(textbox(beerGroup(page, 2), 'Nombre de la cerveza')).toHaveValue('Noche Cerrada');

    const [retried] = await Promise.all([
      page.waitForResponse(
        (response) => response.url() === entriesUrl && response.request().method() === 'POST',
      ),
      sendButton(page).click(),
    ]);
    expect(retried.status()).toBe(200);
    const retriedAnswer = await retried.text();
    await expect(registeredHeading(page)).toBeVisible();
    await expect(page.getByRole('listitem')).toHaveText(['Lúpulo Feroz', 'Noche Cerrada']);

    // --- One email, listing both ---
    const mail = await waitForMailpitMessageTo(page.request, account.email);
    const { Text } = await fetchMailpitMessageDetail(page.request, mail.ID);
    expect(Text).toContain('Lúpulo Feroz');
    expect(Text).toContain('Noche Cerrada');
    expect(await countMailpitMessagesTo(page.request, account.email)).toBe(1);

    // --- The second competition is filled in; its last places run out while the form is open ---
    await page.goto(`/concursos/${second.slug}/cervezas`);
    await expect(textbox(page, 'Nombre y apellidos')).toHaveValue('Ana Gómez');
    await expect(textbox(page, 'Número de socio ACCE')).toHaveValue('1423');
    await expect(page.getByLabel('Fecha de nacimiento')).toHaveValue('1988-03-09');
    await expect(textbox(page, 'Teléfono')).toHaveValue('600111222');
    await expect(textbox(beerGroup(page, 1), 'Nombre de la cerveza')).toHaveValue('');
    await fillBeer(beerGroup(page, 1), 'Una', '21A');
    await page.getByRole('button', { name: 'Añadir otra cerveza' }).click();
    await fillBeer(beerGroup(page, 2), 'Dos', '20C');
    await consent(page).check();

    const otherTab = await page.context().newPage();
    await otherTab.goto(`/concursos/${second.slug}/cervezas`);
    await fillBeer(beerGroup(otherTab, 1), 'Se adelanta', '21A');
    await consent(otherTab).check();
    await sendButton(otherTab).click();
    await expect(registeredHeading(otherTab)).toBeVisible();
    await otherTab.close();

    await sendButton(page).click();
    await expect(page.getByRole('alert')).toContainText('queda 1 plaza');
    await expect(textbox(beerGroup(page, 2), 'Nombre de la cerveza')).toHaveValue('Dos');

    // --- The organizer has both beers, with blind codes the brewer never saw, and cannot seat
    // the brewer with one of them ---
    await inNewContext(browser, async (organizer) => {
      await loginAsOrganizer(organizer);
      const byStyle = await blindCodesByStyle(organizer, first.id);
      expect([...byStyle.keys()].sort()).toEqual(['20C', '21A']);
      const codes = [...byStyle.values()].flat();
      expect(codes).toHaveLength(2);
      for (const code of codes) {
        expect(lostAnswer).not.toContain(code);
        expect(retriedAnswer).not.toContain(code);
        expect(Text).not.toContain(code);
      }

      await organizer.goto(`/organizer/competitions/${first.id}/judges`);
      await organizer
        .getByLabel('Judge emails (one per line, or comma-separated)')
        .fill(account.email);
      await organizer.getByRole('button', { name: 'Register judges' }).click();
      await expect(organizer.locator('div[aria-label="Registration report"]')).toBeVisible();

      await organizer.goto(`/organizer/competitions/${first.id}/tables`);
      await addTable(organizer, 'Mesa 1');
      const mesa = organizer.locator('article.mesa-card').filter({ hasText: 'Mesa 1' });
      const mesaId = await mesa.getAttribute('data-table-id');
      const ownBeer = byStyle.get('21A')![0];
      await dropBeerOnTable(organizer, ownBeer, organizer.locator(`#beers-${mesaId}`));

      const displayName = account.email.slice(0, account.email.indexOf('@'));
      const seats = organizer.locator(`#judges-${mesaId}`);
      await pointerDrag(organizer, judgeSeat(organizer, displayName), seats);
      const conflict = organizer.getByRole('alertdialog', { name: 'Conflict of interest' });
      await expect(conflict).toContainText(`${displayName} conflicts with: ${ownBeer}`);
      await conflict.getByRole('button', { name: 'Close' }).click();
      await expect(judgeSeat(seats, displayName)).toHaveCount(0);
    });
  });
});

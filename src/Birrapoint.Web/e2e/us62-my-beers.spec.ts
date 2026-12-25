import AxeBuilder from '@axe-core/playwright';
import { test, expect, Browser, Locator, Page } from '@playwright/test';
import { loginAsOrganizer, submitKeycloakLogin } from './support/auth';
import { addTable, dropBeerOnTable } from './support/board';
import { BASE_URL } from './support/env';
import { createUserWithoutRole, deleteUser } from './support/keycloak-admin';
import {
  blindCodesByStyle,
  createCompetition,
  defineCategory,
  goToWizardStep,
  WIZARD_STEPS,
} from './support/organizer-wizard';

// quickstart.md scenario 62 (US62-US64): a brewer sees, corrects, adds and withdraws their beers.

const CATEGORY = 'Estilos clásicos';

interface Published {
  id: string;
  name: string;
  slug: string;
}

// Registration days are calendar days in Spain.
function madridDay(offsetDays: number): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Madrid' }).format(
    new Date(Date.now() + offsetDays * 24 * 60 * 60 * 1000),
  );
}

/** Saves the details step of the wizard with the registration window and limit given. */
async function saveRegistration(
  page: Page,
  id: string,
  window: { from?: string; to: string; entryLimit?: number },
): Promise<void> {
  await page.goto(`/organizer/competitions/${id}`);
  await goToWizardStep(page, id, WIZARD_STEPS.details);
  if (window.from !== undefined) {
    await page.getByLabel('Inicio de inscripciones').fill(window.from);
  }
  await page.getByLabel('Fin de inscripciones').fill(window.to);
  if (window.entryLimit !== undefined) {
    await page.getByLabel('Límite de inscripciones').fill(String(window.entryLimit));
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
}

async function publishOpenCompetition(page: Page, entryLimit?: number): Promise<Published> {
  const name = `E2E Mine ${Date.now()}-${crypto.randomUUID()}`;
  const id = await createCompetition(page, name);
  await defineCategory(page, id, CATEGORY, ['21A', '20C']);
  await saveRegistration(page, id, { from: madridDay(-30), to: madridDay(30), entryLimit });

  await page.goto('/organizer/dashboard');
  const row = page.locator('li.competition-list-row').filter({ hasText: name });
  await row.getByRole('button', { name: 'Publicar', exact: true }).click();
  const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
  await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
  await expect(row.locator('.badge')).toHaveText('Active');

  const href = await row.locator('a[href*="/concursos/"]').getAttribute('href');
  return { id, name, slug: new URL(href!, BASE_URL).pathname.split('/').pop()! };
}

const textbox = (scope: Page | Locator, name: string): Locator =>
  scope.getByRole('textbox', { name, exact: true });

async function fillBeer(beer: Locator, name: string, style: string): Promise<void> {
  await textbox(beer, 'Nombre de la cerveza').fill(name);
  await beer
    .getByRole('combobox', { name: 'Categoría', exact: true })
    .selectOption({ label: CATEGORY });
  await beer.getByRole('combobox', { name: 'Estilo', exact: true }).selectOption(style);
  await textbox(beer, 'Alcohol (% vol.)').fill('6,2');
}

/** Sends the registration form, already open, with one beer or more. */
async function sendBeers(page: Page, beers: [name: string, style: string][]): Promise<void> {
  for (const [index, [name, style]] of beers.entries()) {
    if (index > 0) {
      await page.getByRole('button', { name: 'Añadir otra cerveza' }).click();
    }
    await fillBeer(
      page.getByRole('group', { name: `Cerveza ${index + 1}`, exact: true }),
      name,
      style,
    );
  }
  await page.getByRole('checkbox', { name: 'He leído y acepto el texto de privacidad' }).check();
  await page.getByRole('button', { name: 'Enviar inscripción' }).click();
  await expect(page.getByRole('heading', { name: 'Cervezas registradas' })).toBeVisible();
}

// "Mis cervezas": one region per competition, one article per beer.
const myBeers = async (page: Page): Promise<void> => {
  await page.goto('/brewer/entries');
  await expect(page.getByRole('heading', { level: 1, name: 'Mis cervezas' })).toBeVisible();
};

const competitionRegion = (page: Page, competition: Published): Locator =>
  page.getByRole('region', { name: competition.name });

const beerCard = (page: Page, name: string): Locator =>
  page.getByRole('article').filter({ has: page.getByRole('heading', { name, exact: true }) });

const editLink = (scope: Locator): Locator => scope.getByRole('link', { name: /^Editar/ });
const withdrawButton = (scope: Locator): Locator => scope.getByRole('button', { name: /^Retirar/ });
const addLink = (scope: Locator): Locator => scope.getByRole('link', { name: /Añadir cerveza/ });
const saveButton = (page: Page): Locator => page.getByRole('button', { name: 'Guardar cambios' });

async function assertNoA11yViolations(page: Page): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, JSON.stringify(results.violations, null, 2)).toEqual([]);
}

async function assertNoHorizontalScroll(page: Page): Promise<void> {
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= document.documentElement.clientWidth,
    ),
  ).toBe(true);
}

async function inNewContext(browser: Browser, steps: (page: Page) => Promise<void>): Promise<void> {
  const context = await browser.newContext();
  try {
    await steps(await context.newPage());
  } finally {
    await context.close();
  }
}

test.describe('US62-US64 — a brewer looks after their beers', () => {
  let account: { id: string; email: string; password: string };

  test.beforeAll(async () => {
    account = await createUserWithoutRole(`brewer-${crypto.randomUUID()}@birrapoint.local`);
  });

  test.afterAll(async () => {
    if (account?.id) {
      await deleteUser(account.id);
    }
  });

  test('sees, corrects, adds and withdraws beers while there is time', async ({
    page,
    browser,
  }) => {
    test.setTimeout(300_000);
    let open: Published = { id: '', name: '', slug: '' };
    let limited: Published = { id: '', name: '', slug: '' };

    await inNewContext(browser, async (organizer) => {
      await loginAsOrganizer(organizer);
      open = await publishOpenCompetition(organizer);
      limited = await publishOpenCompetition(organizer, 2);
    });

    // --- Beers in two competitions, the second one full, on a phone ---
    await page.setViewportSize({ width: 360, height: 740 });
    await page.goto(`/concursos/${open.slug}`);
    await page.getByRole('button', { name: 'Inscribir cervezas' }).click();
    await submitKeycloakLogin(page, account.email, account.password);
    await textbox(page, 'Nombre y apellidos').fill('Ana Gómez');
    await page.getByLabel('Fecha de nacimiento').fill('1988-03-09');
    await textbox(page, 'Teléfono').fill('600111222');
    await sendBeers(page, [['Alfa', '21A']]);
    await page.goto(`/concursos/${limited.slug}/cervezas`);
    await sendBeers(page, [
      ['Beta', '21A'],
      ['Gamma', '20C'],
    ]);

    // --- Both competitions listed, without blind codes ---
    await myBeers(page);
    const inOpen = competitionRegion(page, open);
    const inLimited = competitionRegion(page, limited);
    await expect(inOpen.getByRole('article')).toHaveCount(1);
    await expect(inLimited.getByRole('article')).toHaveCount(2);
    await expect(beerCard(page, 'Alfa')).toContainText(CATEGORY);
    await expect(beerCard(page, 'Alfa')).toContainText('21A');
    await expect(addLink(inOpen)).toBeVisible();
    await expect(addLink(inLimited)).toHaveCount(0);
    const listText = await page.locator('main').innerText();
    await inNewContext(browser, async (organizer) => {
      await loginAsOrganizer(organizer);
      for (const competition of [open, limited]) {
        const codes = [...(await blindCodesByStyle(organizer, competition.id)).values()].flat();
        expect(codes.length).toBeGreaterThan(0);
        for (const code of codes) {
          expect(listText).not.toContain(code);
        }
      }
    });
    await assertNoHorizontalScroll(page);
    await assertNoA11yViolations(page);

    // --- A correction, with the same beer open in another tab ---
    await editLink(beerCard(page, 'Alfa')).click();
    await expect(textbox(page, 'Nombre de la cerveza')).toHaveValue('Alfa');
    const otherTab = await page.context().newPage();
    await otherTab.goto(page.url());
    await expect(textbox(otherTab, 'Nombre de la cerveza')).toHaveValue('Alfa');

    // Wrong data changes nothing: the problem is next to the field and what was typed stays.
    await textbox(page, 'Nombre de la cerveza').fill('');
    await textbox(page, 'Alcohol (% vol.)').fill('7,5');
    await saveButton(page).click();
    await expect(textbox(page, 'Nombre de la cerveza')).toHaveAttribute('aria-invalid', 'true');
    await expect(textbox(page, 'Alcohol (% vol.)')).toHaveValue('7,5');
    await assertNoHorizontalScroll(page);
    await assertNoA11yViolations(page);

    await textbox(page, 'Nombre de la cerveza').fill('Alfa corregida');
    await saveButton(page).click();
    await expect(beerCard(page, 'Alfa corregida')).toBeVisible();

    await textbox(otherTab, 'Nombre de la cerveza').fill('Alfa de la otra pestaña');
    await saveButton(otherTab).click();
    await expect(otherTab.getByRole('alert')).toContainText(/ha cambiado|han cambiado/i);
    await expect(textbox(otherTab, 'Nombre de la cerveza')).toHaveValue('Alfa de la otra pestaña');
    await otherTab.getByRole('button', { name: /Cargar los datos actuales/ }).click();
    await expect(textbox(otherTab, 'Nombre de la cerveza')).toHaveValue('Alfa corregida');
    await otherTab.close();

    // --- Another beer from the page: the details are already filled in ---
    await myBeers(page);
    await addLink(inOpen).click();
    await expect(page).toHaveURL(new RegExp(`/concursos/${open.slug}/cervezas$`));
    await expect(textbox(page, 'Nombre y apellidos')).toHaveValue('Ana Gómez');
    await sendBeers(page, [['Delta', '20C']]);

    // --- Withdrawing frees the place in the full competition ---
    await myBeers(page);
    await withdrawButton(beerCard(page, 'Gamma')).click();
    const dialog = page.getByRole('alertdialog');
    await expect(dialog).toContainText(/no se puede deshacer/i);
    await assertNoA11yViolations(page);
    await dialog.getByRole('button', { name: 'Cancelar' }).click();
    await expect(withdrawButton(beerCard(page, 'Gamma'))).toBeVisible();
    await withdrawButton(beerCard(page, 'Gamma')).click();
    await dialog.getByRole('button', { name: /^Retirar/ }).click();
    await expect(beerCard(page, 'Gamma')).toContainText('Retirada');
    await expect(editLink(beerCard(page, 'Gamma'))).toHaveCount(0);
    await expect(withdrawButton(beerCard(page, 'Gamma'))).toHaveCount(0);

    await addLink(inLimited).click();
    await sendBeers(page, [['Épsilon', '20C']]);

    // --- The organizer seats a beer while its edit form is open ---
    await myBeers(page);
    await editLink(beerCard(page, 'Beta')).click();
    await expect(textbox(page, 'Nombre de la cerveza')).toHaveValue('Beta');
    await inNewContext(browser, async (organizer) => {
      await loginAsOrganizer(organizer);
      // The withdrawn beer is gone for the organizer: Beta and Épsilon are left.
      const byStyle = await blindCodesByStyle(organizer, limited.id);
      expect([...byStyle.values()].flat()).toHaveLength(2);

      await organizer.goto(`/organizer/competitions/${limited.id}/tables`);
      await addTable(organizer, 'Mesa 1');
      const mesa = organizer.locator('article.mesa-card').filter({ hasText: 'Mesa 1' });
      const mesaId = await mesa.getAttribute('data-table-id');
      await dropBeerOnTable(
        organizer,
        byStyle.get('21A')![0],
        organizer.locator(`#beers-${mesaId}`),
      );
    });

    await textbox(page, 'Nombre de la cerveza').fill('Beta cambiada');
    await saveButton(page).click();
    await expect(page.getByRole('alert')).toContainText(/ya está asignada a una mesa/i);

    await myBeers(page);
    await expect(beerCard(page, 'Beta')).toContainText(/ya está asignada a una mesa/i);
    await expect(editLink(beerCard(page, 'Beta'))).toHaveCount(0);
    await expect(withdrawButton(beerCard(page, 'Beta'))).toHaveCount(0);

    // --- After the registration window everything is read-only, with the reason ---
    await inNewContext(browser, async (organizer) => {
      await loginAsOrganizer(organizer);
      await saveRegistration(organizer, open.id, { to: madridDay(-1) });
    });

    await myBeers(page);
    for (const name of ['Alfa corregida', 'Delta']) {
      await expect(beerCard(page, name)).toContainText(/inscripci(ón|ones).*cerrad|plazo/i);
      await expect(editLink(beerCard(page, name))).toHaveCount(0);
      await expect(withdrawButton(beerCard(page, name))).toHaveCount(0);
    }
    await expect(addLink(inOpen)).toHaveCount(0);
  });
});

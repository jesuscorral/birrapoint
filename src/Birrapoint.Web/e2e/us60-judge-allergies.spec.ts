import AxeBuilder from '@axe-core/playwright';
import { test, expect, Browser, Locator, Page } from '@playwright/test';
import { loginAsOrganizer, submitKeycloakLogin } from './support/auth';
import { addTable, pointerDrag } from './support/board';
import { BASE_URL } from './support/env';
import { createUserWithoutRole, deleteUser } from './support/keycloak-admin';
import {
  createCompetition,
  defineCategory,
  goToWizardStep,
  judgeSeat,
  setRegistrationWindow,
  WIZARD_STEPS,
} from './support/organizer-wizard';

// quickstart.md scenario 60 (US60, US61): a judge declares allergies, the organizer seats them
// knowing it, and nobody else learns of it.

const GLUTEN = 'Cereales que contienen gluten';
const EGGS = 'Huevos';
const OTHER = 'Kiwi y mango';

interface Account {
  id: string;
  email: string;
  password: string;
}

interface Competition {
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

function competitionRow(page: Page, name: string): Locator {
  return page.locator('li.competition-list-row').filter({ hasText: name });
}

async function confirmAdvance(page: Page): Promise<void> {
  const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
  await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
  await expect(dialog).not.toBeVisible();
}

async function publishCompetition(page: Page): Promise<Competition> {
  const name = `E2E Allergies ${Date.now()}-${crypto.randomUUID()}`;
  const id = await createCompetition(page, name);
  await defineCategory(page, id, 'Estilos clásicos', ['21A']);
  await setRegistrationWindow(page, id, madridDay(-30), madridDay(30));

  await page.goto('/organizer/dashboard');
  const row = competitionRow(page, name);
  await row.getByRole('button', { name: 'Publicar', exact: true }).click();
  await confirmAdvance(page);
  await expect(row.locator('.badge')).toHaveText('Active');

  const href = await row.locator('a[href*="/concursos/"]').getAttribute('href');
  return { id, name, slug: new URL(href!, BASE_URL).pathname.split('/').pop()! };
}

async function openReview(page: Page, competitionId: string): Promise<void> {
  await page.goto(`/organizer/competitions/${competitionId}`);
  await goToWizardStep(page, competitionId, WIZARD_STEPS.importJudges);
  await expect(page.getByRole('heading', { name: 'Solicitudes de jueces' })).toBeVisible();
}

function applicantRow(page: Page, email: string): Locator {
  return page
    .getByRole('region', { name: 'Solicitudes de jueces' })
    .getByRole('row')
    .filter({ hasText: email });
}

const sendButton = (page: Page): Locator => page.getByRole('button', { name: 'Enviar solicitud' });

const allergen = (scope: Page | Locator, name: string): Locator =>
  scope.getByRole('checkbox', { name, exact: true });

const otherField = (scope: Page | Locator): Locator =>
  scope.getByRole('textbox', { name: 'Otras alergias o intolerancias', exact: true });

const consent = (scope: Page | Locator): Locator =>
  scope.getByRole('checkbox', { name: /^Doy mi consentimiento explícito/ });

async function expectPending(page: Page): Promise<void> {
  await expect(page.getByRole('region', { name: 'Tu solicitud' })).toContainText(
    'Estado: Pendiente',
  );
}

/** From the public page to the form, signing in on the way. */
async function openFormSignedOut(
  page: Page,
  competition: Competition,
  account: Account,
): Promise<void> {
  await page.goto(`/concursos/${competition.slug}`);
  await page.getByRole('button', { name: 'Inscribirme como juez' }).click();
  await submitKeycloakLogin(page, account.email, account.password);
  await expect(page).toHaveURL(new RegExp(`/concursos/${competition.slug}/juez$`));
  await expect(sendButton(page)).toBeVisible();
}

async function assertNoA11yViolations(page: Page): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, JSON.stringify(results.violations, null, 2)).toEqual([]);
}

/** The judge's panel opened from the board with the keyboard, then closed. */
async function openSeatPanel(page: Page, seat: Locator, check: (panel: Locator) => Promise<void>) {
  await seat.focus();
  await page.keyboard.press('Enter');
  const panel = page.getByRole('dialog');
  await expect(panel).toBeVisible();
  await check(panel);
  await panel.getByRole('button', { name: 'Close', exact: true }).click();
  await expect(panel).not.toBeVisible();
}

const markedSeat = (scope: Page | Locator): Locator =>
  scope.getByRole('button', {
    name: 'Judge Test User — alergias o intolerancias declaradas — view details',
    exact: true,
  });

async function newPage(browser: Browser, width = 1280): Promise<Page> {
  const context = await browser.newContext({ viewport: { width, height: 800 } });
  return context.newPage();
}

test.describe('US60-US61 — judge allergies', () => {
  const accounts: Account[] = [];

  async function newAccount(label: string): Promise<Account> {
    const account = await createUserWithoutRole(`${label}-${crypto.randomUUID()}@birrapoint.local`);
    accounts.push(account);
    return account;
  }

  test.afterAll(async () => {
    for (const account of accounts.splice(0)) {
      await deleteUser(account.id);
    }
  });

  test('a judge declares allergies and only the organizer sees them', async ({ browser }) => {
    test.setTimeout(300_000);
    const declaring = await newAccount('allergic');
    const silent = await newAccount('silent');

    const organizer = await newPage(browser);
    await loginAsOrganizer(organizer);
    const first = await publishCompetition(organizer);
    const second = await publishCompetition(organizer);

    // --- The question is optional and explained; declaring needs consent ---
    const judge = await newPage(browser, 360);
    await openFormSignedOut(judge, first, declaring);
    const question = judge.getByRole('group', { name: 'Alergias e intolerancias' });
    await expect(question).toContainText('Es opcional');
    await expect(question).toContainText('Solo la organización de este concurso');
    await expect(consent(judge)).toHaveCount(0);
    await allergen(judge, GLUTEN).check();
    await otherField(judge).fill(OTHER);
    await expect(consent(judge)).not.toBeChecked();
    await assertNoA11yViolations(judge);

    await sendButton(judge).click();
    await expect(consent(judge)).toHaveAccessibleDescription(/marca el consentimiento/);
    await expect(allergen(judge, GLUTEN)).toBeChecked();
    await expect(otherField(judge)).toHaveValue(OTHER);
    await expect(judge.getByRole('region', { name: 'Tu solicitud' })).toHaveCount(0);
    await assertNoA11yViolations(judge);

    await consent(judge).check();
    await sendButton(judge).click();
    await expectPending(judge);

    // --- The second form is filled in, without the consent ---
    await judge.goto(`/concursos/${second.slug}/juez`);
    await expect(allergen(judge, GLUTEN)).toBeChecked();
    await expect(otherField(judge)).toHaveValue(OTHER);
    await expect(consent(judge)).not.toBeChecked();

    // --- Declaring nothing asks for no consent ---
    const other = await newPage(browser, 360);
    await openFormSignedOut(other, first, silent);
    await expect(consent(other)).toHaveCount(0);
    await sendButton(other).click();
    await expectPending(other);

    // --- The organizer sees it in the review and on the board ---
    await openReview(organizer, first.id);
    await expect(applicantRow(organizer, declaring.email)).toContainText(GLUTEN);
    await expect(applicantRow(organizer, declaring.email)).toContainText(`Otros: ${OTHER}`);
    await expect(applicantRow(organizer, silent.email)).toContainText('No declaradas');
    await assertNoA11yViolations(organizer);
    for (const account of [declaring, silent]) {
      await applicantRow(organizer, account.email)
        .getByRole('button', { name: /^Aceptar a/ })
        .click();
      await expect(applicantRow(organizer, account.email)).toContainText('Aceptada');
    }

    await organizer.goto(`/organizer/competitions/${first.id}/tables`);
    await addTable(organizer, 'Mesa 1');
    const mesa = organizer.locator('article.mesa-card').filter({ hasText: 'Mesa 1' });
    const mesaId = await mesa.getAttribute('data-table-id');
    const unassigned = organizer.locator('#judges-unassigned');
    const seats = organizer.locator(`#judges-${mesaId}`);

    // Marked with a word before being seated; the judge who declared nothing is not marked.
    await expect(markedSeat(unassigned)).toContainText('Alergia');
    await expect(judgeSeat(unassigned, 'Test User')).not.toContainText('Alergia');
    await openSeatPanel(organizer, markedSeat(unassigned), async (panel) => {
      await expect(panel).toContainText(GLUTEN);
      await expect(panel).toContainText(OTHER);
      await assertNoA11yViolations(organizer);
    });
    await openSeatPanel(organizer, judgeSeat(unassigned, 'Test User'), async (panel) => {
      await expect(panel).not.toContainText(/alerg/i);
    });

    await pointerDrag(organizer, markedSeat(unassigned), seats);
    await expect(markedSeat(seats)).toContainText('Alergia');
    await pointerDrag(organizer, judgeSeat(unassigned, 'Test User'), seats);
    await expect(judgeSeat(seats, 'Test User')).toBeVisible();
    await assertNoA11yViolations(organizer);

    // --- The judge corrects the answer while seated ---
    await judge.goto('/judge/applications');
    const mine = judge.getByRole('listitem').filter({ hasText: first.name });
    await mine.getByRole('button', { name: `Corregir alergias: ${first.name}` }).click();
    const correction = judge.getByRole('form', { name: `Corregir alergias: ${first.name}` });
    await expect(allergen(correction, GLUTEN)).toBeChecked();
    await expect(consent(correction)).not.toBeChecked();
    await allergen(correction, GLUTEN).uncheck();
    await allergen(correction, EGGS).check();
    await consent(correction).check();
    await assertNoA11yViolations(judge);
    await correction.getByRole('button', { name: 'Guardar' }).click();
    await expect(judge.getByRole('status')).toContainText(`Alergias guardadas para ${first.name}`);
    await expect(mine).toContainText(EGGS);
    await expect(mine).toContainText('Estado: Aceptada');

    await organizer.reload();
    await expect(markedSeat(seats)).toBeVisible();
    await openSeatPanel(organizer, markedSeat(seats), async (panel) => {
      await expect(panel).toContainText(EGGS);
      await expect(panel).toContainText(OTHER);
      await expect(panel).not.toContainText(GLUTEN);
    });

    // --- The other judge at the table learns nothing ---
    await other.goto('/judge/tables');
    await other.getByRole('link', { name: /Mesa 1/ }).click();
    // The colleague is listed, so the absence below is about a page that shows them.
    await expect(other.getByText('Test User').first()).toBeVisible();
    await expect(other.locator('body')).not.toContainText(/alerg/i);
    await expect(other.locator('body')).not.toContainText(OTHER);

    // --- No change once in evaluation ---
    await organizer.goto('/organizer/dashboard');
    await competitionRow(organizer, first.name)
      .getByRole('button', { name: 'Start evaluation', exact: true })
      .click();
    await confirmAdvance(organizer);
    await expect(competitionRow(organizer, first.name).locator('.badge')).toHaveText(
      'InEvaluation',
    );

    await judge.reload();
    await expect(mine).toContainText(EGGS);
    await expect(mine.getByRole('button', { name: /^Corregir alergias/ })).toHaveCount(0);
    await expect(mine).toContainText('la evaluación ha empezado');

    await organizer.context().close();
    await judge.context().close();
    await other.context().close();
  });
});

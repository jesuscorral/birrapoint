import path from 'node:path';
import AxeBuilder from '@axe-core/playwright';
import { test, expect, Browser, Locator, Page } from '@playwright/test';
import { loginAsOrganizer, submitKeycloakLogin } from './support/auth';
import { addTable, pointerDrag } from './support/board';
import { BASE_URL } from './support/env';
import { createUserWithoutRole, deleteUser } from './support/keycloak-admin';
import {
  countMailpitMessagesTo,
  fetchMailpitMessageDetail,
  waitForMailpitMessageTo,
} from './support/mailpit';
import {
  createCompetition,
  defineCategory,
  goToWizardStep,
  judgeSeat,
  setRegistrationWindow,
  WIZARD_STEPS,
} from './support/organizer-wizard';

// quickstart.md scenario 54 (US54-US56): judges apply from the public page and the organizer
// accepts or rejects them.

const FIXTURE_PATH = path.resolve(__dirname, 'fixtures/tables-assignment.xlsx');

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

/** Imports the three fixture beers, making the first one belong to `ownerEmail`. */
async function importBeersOwnedBy(
  page: Page,
  competitionId: string,
  ownerEmail: string,
): Promise<void> {
  await goToWizardStep(page, competitionId, WIZARD_STEPS.importEntries);
  await page.getByLabel('Archivo de inscripciones (.xlsx)').setInputFiles(FIXTURE_PATH);
  await page.getByRole('button', { name: 'Subir archivo' }).click();
  const rows = page.getByRole('region', { name: 'Filas importadas' });
  await expect(rows).toBeVisible({ timeout: 60_000 });

  await page.getByRole('button', { name: 'Editar fila #1' }).click();
  await page.locator('.import-row__editor').getByLabel('Correo electrónico').fill(ownerEmail);
  await page.getByRole('button', { name: 'Guardar fila' }).click();
  await expect(rows.locator('.import-row').filter({ hasText: 'Válida' })).toHaveCount(3);

  await page.getByRole('button', { name: 'Consolidar' }).click();
  await expect(page.getByText('Importación consolidada')).toBeVisible();
}

async function publishCompetition(page: Page, ownerEmail?: string): Promise<Competition> {
  const name = `E2E Judges ${Date.now()}-${crypto.randomUUID()}`;
  const id = await createCompetition(page, name);
  await defineCategory(page, id, 'Estilos clásicos', ['21A', '20C', '1A']);
  if (ownerEmail) {
    await importBeersOwnedBy(page, id, ownerEmail);
  }
  await setRegistrationWindow(page, id, madridDay(-30), madridDay(30));

  await page.goto('/organizer/dashboard');
  const row = competitionRow(page, name);
  await row.getByRole('button', { name: 'Publicar', exact: true }).click();
  await confirmAdvance(page);
  await expect(row.locator('.badge')).toHaveText('Active');

  const href = await row.locator('a[href*="/concursos/"]').getAttribute('href');
  return { id, name, slug: new URL(href!, BASE_URL).pathname.split('/').pop()! };
}

function competitionRow(page: Page, name: string): Locator {
  return page.locator('li.competition-list-row').filter({ hasText: name });
}

async function confirmAdvance(page: Page): Promise<void> {
  const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
  await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
  await expect(dialog).not.toBeVisible();
}

async function openReview(page: Page, competitionId: string): Promise<void> {
  await page.goto(`/organizer/competitions/${competitionId}`);
  await goToWizardStep(page, competitionId, WIZARD_STEPS.judges);
  await expect(page.getByRole('heading', { name: 'Solicitudes de jueces' })).toBeVisible();
}

function applicantRow(page: Page, email: string): Locator {
  return page
    .getByRole('region', { name: 'Solicitudes de jueces' })
    .getByRole('row')
    .filter({ hasText: email });
}

const sendButton = (page: Page): Locator => page.getByRole('button', { name: 'Enviar solicitud' });

const textbox = (page: Page, name: string): Locator =>
  page.getByRole('textbox', { name, exact: true });

async function expectStatus(page: Page, status: string): Promise<void> {
  await expect(page.getByRole('region', { name: 'Tu solicitud' })).toContainText(
    `Estado: ${status}`,
  );
  await expect(sendButton(page)).toHaveCount(0);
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

async function newPage(browser: Browser, width = 1280): Promise<Page> {
  const context = await browser.newContext({ viewport: { width, height: 800 } });
  return context.newPage();
}

test.describe('US54-US56 — judge applications', () => {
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

  test(
    'judges apply, the organizer chooses and the choice freezes at evaluation',
    { tag: '@smoke' },
    async ({ browser }) => {
      test.setTimeout(300_000);
      const accepted = await newAccount('applicant-a');
      const rejected = await newAccount('applicant-b');

      const organizer = await newPage(browser);
      await loginAsOrganizer(organizer);
      const first = await publishCompetition(organizer, accepted.email);
      const second = await publishCompetition(organizer);

      // --- Apply, on a phone ---
      const judge = await newPage(browser, 360);
      await openFormSignedOut(judge, first, accepted);
      await expect(judge.getByText(accepted.email)).toBeVisible();
      await expect(judge.getByText('Test User')).toBeVisible();
      await assertNoA11yViolations(judge);
      await textbox(judge, 'Rango BJCP').fill('Certificado');
      await textbox(judge, 'BJCP ID').fill('E1234');
      await textbox(judge, 'Categoría preferida').fill('IPA');
      await textbox(judge, 'Preferencias').fill('Mesa de mañana');
      await sendButton(judge).click();
      await expectStatus(judge, 'Pendiente');
      await judge.reload();
      await expectStatus(judge, 'Pendiente');

      // --- The second form is filled in; withdraw there and apply again ---
      await judge.goto(`/concursos/${second.slug}/juez`);
      await expect(textbox(judge, 'Rango BJCP')).toHaveValue('Certificado');
      await expect(textbox(judge, 'BJCP ID')).toHaveValue('E1234');
      await expect(textbox(judge, 'Categoría preferida')).toHaveValue('IPA');
      await expect(textbox(judge, 'Preferencias')).toHaveValue('Mesa de mañana');
      await sendButton(judge).click();
      await expectStatus(judge, 'Pendiente');

      await judge.getByRole('button', { name: 'Retirar solicitud' }).click();
      await judge
        .getByRole('alertdialog', { name: 'Retirar solicitud' })
        .getByRole('button', { name: 'Sí, retirar' })
        .click();
      await expectStatus(judge, 'Retirada');
      await judge.getByRole('button', { name: 'Volver a solicitar' }).click();
      await sendButton(judge).click();
      await expectStatus(judge, 'Pendiente');

      const other = await newPage(browser, 360);
      await openFormSignedOut(other, first, rejected);
      await sendButton(other).click();
      await expectStatus(other, 'Pendiente');

      // --- The organizer accepts one and rejects the other ---
      await openReview(organizer, first.id);
      await expect(applicantRow(organizer, accepted.email)).toContainText('Certificado');
      await assertNoA11yViolations(organizer);
      await applicantRow(organizer, accepted.email)
        .getByRole('button', { name: /^Aceptar a/ })
        .click();
      await expect(applicantRow(organizer, accepted.email)).toContainText('Aceptada');
      await applicantRow(organizer, rejected.email)
        .getByRole('button', { name: /^Rechazar a/ })
        .click();
      await expect(applicantRow(organizer, rejected.email)).toContainText('Rechazada');

      for (const account of [accepted, rejected]) {
        const mail = await waitForMailpitMessageTo(organizer.request, account.email);
        const detail = await fetchMailpitMessageDetail(organizer.request, mail.ID);
        expect(`${mail.Subject}\n${detail.Text}`).toContain(first.name);
        expect(await countMailpitMessagesTo(organizer.request, account.email)).toBe(1);
      }

      await other.reload();
      await expectStatus(other, 'Rechazada');

      // --- Only the accepted judge is on the board, and their beer is marked before any seat ---
      await organizer.goto(`/organizer/competitions/${first.id}/tables`);
      await addTable(organizer, 'Mesa 1');
      const mesa = organizer.locator('article.mesa-card').filter({ hasText: 'Mesa 1' });
      const mesaId = await mesa.getAttribute('data-table-id');
      const unassigned = organizer.locator('#judges-unassigned');
      await expect(unassigned.getByRole('button', { name: /^Judge / })).toHaveCount(1);
      await expect(organizer.locator('.beer-token--bos-flagged')).toHaveCount(1);

      const seats = organizer.locator(`#judges-${mesaId}`);
      await pointerDrag(organizer, judgeSeat(unassigned, 'Test User'), seats);
      await expect(judgeSeat(seats, 'Test User')).toBeVisible();

      await openReview(organizer, first.id);
      await applicantRow(organizer, accepted.email)
        .getByRole('button', { name: /^Rechazar a/ })
        .click();
      await expect(organizer.getByRole('alert').filter({ hasText: 'Mesa 1' })).toContainText(
        'No se puede rechazar',
      );
      await expect(applicantRow(organizer, accepted.email)).toContainText('Aceptada');

      // --- The accepted judge sees the competition in their workspace and both applications ---
      await judge.goto('/judge/tables');
      await expect(judge.getByRole('link', { name: /Mesa 1/ })).toBeVisible();
      await judge.getByRole('link', { name: 'Mis solicitudes' }).click();
      await expect(judge).toHaveURL(/\/judge\/applications$/);
      const mine = judge.getByRole('listitem');
      await expect(mine.filter({ hasText: first.name })).toContainText('Estado: Aceptada');
      await expect(mine.filter({ hasText: second.name })).toContainText('Estado: Pendiente');
      await assertNoA11yViolations(judge);

      // --- No decision once in evaluation, even from a screen opened before ---
      const dashboard = await organizer.context().newPage();
      await dashboard.goto('/organizer/dashboard');
      await competitionRow(dashboard, first.name)
        .getByRole('button', { name: 'Start evaluation', exact: true })
        .click();
      await confirmAdvance(dashboard);
      await expect(competitionRow(dashboard, first.name).locator('.badge')).toHaveText(
        'InEvaluation',
      );

      await applicantRow(organizer, rejected.email)
        .getByRole('button', { name: /^Aceptar a/ })
        .click();
      await expect(
        organizer.getByRole('alert').filter({ hasText: 'La selección de jueces está cerrada' }),
      ).toBeVisible();
      await expect(applicantRow(organizer, rejected.email)).toContainText('Rechazada');
      await expect(organizer.getByRole('button', { name: /^(Aceptar|Rechazar) a/ })).toHaveCount(0);
      expect(await countMailpitMessagesTo(organizer.request, rejected.email)).toBe(1);

      await organizer.context().close();
      await judge.context().close();
      await other.context().close();
    },
  );
});

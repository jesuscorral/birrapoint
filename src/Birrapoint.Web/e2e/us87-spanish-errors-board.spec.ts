import AxeBuilder from '@axe-core/playwright';
import { test, expect } from '@playwright/test';
import type { Locator, Page } from '@playwright/test';
import { loginAsOrganizer } from './support/auth';
import { addTable } from './support/board';
import { brewersLink, openBeersStep, registerBeers, SETUP_STYLES } from './support/brewers';
import { publishWithJudges } from './support/judges';
import { createJudgeUser, deleteUser } from './support/keycloak-admin';
import type { ProvisionedJudge } from './support/keycloak-admin';
import {
  beerToken,
  blindCodeForStyle,
  createCompetition,
  defineCategory,
  judgeSeat,
} from './support/organizer-wizard';

// quickstart.md scenarios 87 and 88 (US87, US88): the board and the errors speak Spanish.

const API_TEXT = 'English text of the API';
const ENGLISH =
  /\b(the|table|tables|judge|judges|beer|beers|entry|entries|view|details|assigned|unassigned|style|category|move|close|dismiss|conflict|error)\b/i;

async function expectNoA11yViolations(page: Page, label: string): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, `${label}: ${JSON.stringify(results.violations, null, 2)}`).toEqual(
    [],
  );
}

/** What is read on the screen and what a screen reader says. */
async function expectSpanish(part: Locator): Promise<void> {
  expect(await part.innerText()).not.toMatch(ENGLISH);
  expect(await part.ariaSnapshot()).not.toMatch(ENGLISH);
}

test.describe('US87, US88: errors and tables board in Spanish', () => {
  let person: ProvisionedJudge;

  test.beforeAll(async () => {
    person = await createJudgeUser(`us87-${crypto.randomUUID()}@birrapoint.local`, 'Ana Prueba');
  });

  test.afterAll(async () => {
    if (person?.id) {
      await deleteUser(person.id);
    }
  });

  test('the organizer goes through the board and several errors', async ({ page, browser }) => {
    test.setTimeout(150_000);

    await loginAsOrganizer(page);
    const competitionId = await createCompetition(page, `E2E Español ${crypto.randomUUID()}`);
    await defineCategory(page, competitionId, 'Clásicos', SETUP_STYLES);
    await publishWithJudges(page, browser, competitionId, [person]);
    await openBeersStep(page, competitionId);
    const link = (await brewersLink(page).innerText()).trim();
    await registerBeers(browser, link, person, [{ style: '21A' }]);
    const blindCode = await blindCodeForStyle(page, competitionId, '21A');

    await page.goto(`/organizer/competitions/${competitionId}/tables`);
    await expect(page.locator('html')).toHaveAttribute('lang', 'es');
    const board = page.locator('app-table-board');

    // --- US87: a rejected field, an error without type and no connection ---
    await addTable(page, 'Mesa 1');
    await expect(page.locator('article.mesa-card')).toHaveCount(1);
    await addTable(page, 'Mesa 1');
    const nameInput = page.getByLabel('Nombre de la mesa');
    await expect(nameInput).toHaveAccessibleDescription(/no puede repetirse/);
    await expectSpanish(board);
    await expectNoA11yViolations(page, 'repeated name');

    const tablesUrl = `**/api/v1/competitions/${competitionId}/tables`;
    const alert = board.getByRole('alert');
    await page.route(tablesUrl, (route) =>
      route.fulfill({
        status: 409,
        contentType: 'application/problem+json',
        json: { type: 'about:blank', title: API_TEXT, detail: API_TEXT, status: 409 },
      }),
    );
    await nameInput.fill('Mesa 2');
    await page.getByRole('button', { name: 'Añadir mesa' }).click();
    await expect(alert).toContainText('No hemos podido completar la acción');
    await expect(alert).not.toContainText(API_TEXT);
    await page.unroute(tablesUrl);

    await page.route(tablesUrl, (route) => route.abort());
    await page.getByRole('button', { name: 'Añadir mesa' }).click();
    await expect(alert).toContainText('Comprueba tu conexión');
    await page.unroute(tablesUrl);

    // --- US88: the board, its dialogs and the conflict of interest ---
    await beerToken(page, blindCode).click();
    const beerDialog = page.getByRole('dialog', { name: 'Detalles de la cerveza' });
    await expectSpanish(beerDialog);
    await expectNoA11yViolations(page, 'beer dialog');
    await beerDialog.getByLabel('Mover a').selectOption({ label: 'Mesa 1' });
    await beerDialog.getByRole('button', { name: 'Mover', exact: true }).click();
    await expect(beerToken(page.locator('article.mesa-card'), blindCode)).toBeVisible();

    await judgeSeat(page, person.name).click();
    const judgeDialog = page.getByRole('dialog', { name: 'Detalles del juez' });
    await expectSpanish(judgeDialog);
    await expectNoA11yViolations(page, 'judge dialog');
    await judgeDialog.getByLabel('Mover a').selectOption({ label: 'Mesa 1' });
    await judgeDialog.getByRole('button', { name: 'Mover', exact: true }).click();
    const conflict = page.getByRole('alertdialog', { name: 'Conflicto de interés' });
    await expect(conflict).toContainText(`${person.name} tiene un conflicto con: ${blindCode}`);
    await expectSpanish(conflict);
    await expectNoA11yViolations(page, 'conflict of interest');
    await conflict.getByRole('button', { name: 'Cerrar' }).click();

    // --- US87: an email with results that failed ---
    await page.route(`**/api/v1/competitions/${competitionId}/dispatch`, (route) =>
      route.fulfill({
        json: [
          {
            participantId: crypto.randomUUID(),
            email: 'ana@birrapoint.local',
            status: 'Failed',
            attempts: 3,
            lastError: 'Mailbox full',
          },
        ],
      }),
    );
    await page.goto(`/organizer/competitions/${competitionId}/dispatch`);
    const row = page.getByRole('row').filter({ hasText: 'ana@birrapoint.local' });
    await expect(row).toContainText('No se ha podido enviar el correo.');
    await expect(row.locator('[lang="en"]')).toHaveText('Mailbox full');
    await expectNoA11yViolations(page, 'results');
  });
});

import { test, expect, Page, Locator } from '@playwright/test';
import { goToLogin, submitKeycloakLogin } from './support/auth';
import {
  createCompetition,
  defineCategory,
  setRegistrationWindow,
} from './support/organizer-wizard';

// quickstart.md scenario 13 / spec.md US13 (FR-050/FR-051): an organizer with two competitions in
// different lifecycle states logs in, confirms both are listed with the correct
// name/venue/dates/state, opens each and lands in the screen appropriate to its state (the
// setup wizard for Draft, the tables screen for Active+), then separately starts and completes
// creating a brand-new competition from the same screen. Acceptance Scenario 5 (and its paired
// edge case) additionally cover the dashboard's confirm-then-advance lifecycle control: a
// single-step forward transition per FR-006, and the FR-036 block when advancing to Finalized
// while a table remains open.
//
// Scoping note (per task instructions): this spec does not exercise the zero-competitions empty
// state. The shared `organizer`/`organizer` account used across this whole E2E suite accumulates
// competitions from every other spec's run and is never actually empty by the time this test
// runs, and forcing that state would require deleting the shared account's competitions —
// destructive to every other spec that depends on them. The empty-state branch (acceptance
// scenario 4) is already covered by OrganizerDashboardComponent's own Jest spec
// (src/Birrapoint.Web/src/app/features/dashboard/organizer-dashboard.component.spec.ts:
// "shows an empty state with a create action when the organizer has no competitions").

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

function uniqueCompetitionName(label: string): string {
  return `E2E Dashboard Comp ${label} ${Date.now()}-${crypto.randomUUID()}`;
}

function dashboardItem(page: Page, name: string): Locator {
  return page.locator('a.competition-list-item').filter({ hasText: name });
}

// The advance-state button lives as a sibling of the navigation `<a>` inside the shared
// `<li class="competition-list-row">` (FR-051) — a row-scoped locator is what lets us find
// it without also matching another competition's identically-labelled action.
function competitionRow(page: Page, name: string): Locator {
  return page.locator('li.competition-list-row').filter({ hasText: name });
}

// Drives the real advance-state UI: click the row's action, confirm the resulting
// `alertdialog`, and wait for it to close. Caller must already be on /organizer/dashboard. Works
// for both the success path (list refetches, badge updates in place) and the two documented 409
// paths (component closes the dialog and renders a `role="alert"` message either way) — assertions
// on the outcome are left to the caller.
async function advanceCompetitionState(
  page: Page,
  competitionName: string,
  actionLabel: string,
): Promise<void> {
  const row = competitionRow(page, competitionName);
  await row.getByRole('button', { name: actionLabel, exact: true }).click();

  const dialog = page.getByRole('alertdialog', { name: 'Confirmar cambio de estado' });
  await expect(dialog).toBeVisible();
  await expect(dialog.getByRole('heading', { name: actionLabel, exact: true })).toBeVisible();
  await expect(dialog).toContainText(`"${competitionName}" pasará al estado`);

  await dialog.getByRole('button', { name: 'Confirmar', exact: true }).click();
  await expect(dialog).not.toBeVisible();
}

// Mirrors us6-order.spec.ts's mesaCard (via us5-tables.spec.ts): locates a table card by its name
// heading, scoped so it doesn't match on substrings of other tables' names.
function tableCard(page: Page, name: string): Locator {
  return page
    .locator('article.mesa-card')
    .filter({ has: page.getByRole('heading', { level: 3, name, exact: true }) });
}

test.describe('US13 — organizer competition selection', () => {
  test.beforeEach(async ({ page }) => {
    await goToLogin(page);
    await submitKeycloakLogin(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);
    await page.waitForURL('**/organizer/dashboard');
  });

  test('lists owned competitions with correct state badges, routes to the state-appropriate screen, and opens an empty wizard for a new one', async ({
    page,
  }) => {
    test.setTimeout(60_000);

    const draftName = uniqueCompetitionName('Draft');
    const activeName = uniqueCompetitionName('Active');

    // --- Competition A: created via the wizard, left untouched -> stays Draft ---
    const competitionIdA = await createCompetition(page, draftName);

    // --- Competition B: created via the wizard, then advanced to Active through the real
    // dashboard control (Acceptance Scenario 5) ---
    const competitionIdB = await createCompetition(page, activeName);
    await defineCategory(page, competitionIdB, 'Estilos clásicos', ['21A']);
    await setRegistrationWindow(page, competitionIdB);

    await page.goto('/organizer/dashboard');
    await advanceCompetitionState(page, activeName, 'Publicar');

    // --- Acceptance scenario 1: dashboard lists both, each with name/venue/dates/state ---
    const itemA = dashboardItem(page, draftName);
    await expect(itemA).toBeVisible();
    await expect(itemA.locator('.competition-venue')).toHaveText('Salón de Actos, Madrid');
    await expect(itemA.locator('.competition-dates')).toHaveText('2026-09-01 – 2026-09-03');
    const badgeA = itemA.locator('.badge');
    await expect(badgeA).toHaveClass(/badge--draft/);
    await expect(badgeA).toHaveText('Borrador');

    const itemB = dashboardItem(page, activeName);
    await expect(itemB).toBeVisible();
    await expect(itemB.locator('.competition-venue')).toHaveText('Salón de Actos, Madrid');
    await expect(itemB.locator('.competition-dates')).toHaveText('2026-09-01 – 2026-09-03');
    const badgeB = itemB.locator('.badge');
    await expect(badgeB).toHaveClass(/badge--active/);
    await expect(badgeB).toHaveText('Activa');

    // --- Acceptance scenario 2 (Draft -> setup wizard) ---
    await dashboardItem(page, draftName).click();
    await page.waitForURL(new RegExp(`/organizer/competitions/${competitionIdA}(\\?step=\\d)?$`));
    await expect(page.getByLabel('Nombre de la competición')).toHaveValue(draftName);

    // --- Acceptance scenario 2 (Active -> wizard's tables step, the relevant management view) ---
    await page.goto('/organizer/dashboard');
    await dashboardItem(page, activeName).click();
    await page.waitForURL(new RegExp(`/organizer/competitions/${competitionIdB}\\?step=6$`));
    await expect(page.getByRole('heading', { level: 2, name: 'Mesas' })).toBeVisible();

    // --- Acceptance scenario 3: "new competition" opens the wizard empty ---
    await page.goto('/organizer/dashboard');
    await page.getByRole('link', { name: 'Nueva competición' }).click();
    await page.waitForURL('**/organizer/competitions/new');
    await expect(page.getByLabel('Nombre de la competición')).toHaveValue('');
  });

  test('confirming the advance-state action moves a Draft competition to Active in place and relabels the next action (Acceptance Scenario 5)', async ({
    page,
  }) => {
    const name = uniqueCompetitionName('Advance');
    const competitionId = await createCompetition(page, name);
    await defineCategory(page, competitionId, 'Estilos clásicos', ['21A']);
    await setRegistrationWindow(page, competitionId);

    await page.goto('/organizer/dashboard');
    const badge = competitionRow(page, name).locator('.badge');
    await expect(badge).toHaveText('Borrador');

    await advanceCompetitionState(page, name, 'Publicar');

    // No navigation/reload -- still on the dashboard, badge updated in place from the refetch.
    await expect(page).toHaveURL(/\/organizer\/dashboard$/);
    await expect(badge).toHaveText('Activa');
    await expect(badge).toHaveClass(/badge--active/);

    // Next-state relabeling: the same row's action now reads the Active -> InEvaluation label.
    await expect(
      competitionRow(page, name).getByRole('button', { name: 'Iniciar evaluación', exact: true }),
    ).toBeVisible();
  });

  test('blocks advancing to Finalized while a table remains open, naming the blocking table (Acceptance Scenario 5 edge case)', async ({
    page,
  }) => {
    test.setTimeout(60_000);

    const name = uniqueCompetitionName('Blocked');
    const competitionId = await createCompetition(page, name);
    await defineCategory(page, competitionId, 'Estilos clásicos', ['21A']);
    await setRegistrationWindow(page, competitionId);

    await page.goto('/organizer/dashboard');
    await advanceCompetitionState(page, name, 'Publicar'); // Draft -> Active
    await expect(competitionRow(page, name).locator('.badge')).toHaveText('Activa');

    // A table must exist and stay open (never closed) to trigger FR-036's block. Table creation
    // requires Draft/Active (src/Modules/BirraPoint.Judging/Tables/Create/Handler.cs), so it
    // happens here while the competition is still Active; no judges/beers are needed — an
    // otherwise-empty table still defaults to TableState.Open until explicitly closed.
    await page.goto(`/organizer/competitions/${competitionId}/tables`);
    await expect(page.getByRole('heading', { name: 'Gestión de mesas' })).toBeVisible();
    await page.getByLabel('Nombre de la mesa').fill('Blocking Table');
    await page.getByRole('button', { name: 'Añadir mesa' }).click();
    await expect(tableCard(page, 'Blocking Table')).toBeVisible();

    await page.goto('/organizer/dashboard');
    await advanceCompetitionState(page, name, 'Iniciar evaluación'); // Active -> InEvaluation
    const badge = competitionRow(page, name).locator('.badge');
    await expect(badge).toHaveText('En evaluación');

    // Attempt InEvaluation -> Finalized: blocked because the table above is still open.
    await advanceCompetitionState(page, name, 'Finalizar');

    const alert = page.locator('[role="alert"]');
    await expect(alert).toContainText('Mesas sin cerrar: 1');

    // The transition was rejected server-side: the refetched list still shows InEvaluation, not a
    // silently-applied Finalized.
    await expect(badge).toHaveText('En evaluación');
    await expect(badge).toHaveClass(/badge--inevaluation/);
  });
});

import path from 'node:path';
import { test, expect, Page, Locator } from '@playwright/test';
import { createJudgeUser, deleteUser, ProvisionedJudge } from './support/keycloak-admin';
import { goToLogin, submitKeycloakLogin, loginAsJudge } from './support/auth';
import { waitForMailpitMessageTo, fetchMailpitMessageDetail } from './support/mailpit';
import { waitForDraftWithComments } from './support/offline';
import {
  createCompetition,
  blindCodeForStyle,
  defineCategory,
  importEntries,
  notifyJudges,
  setRegistrationWindow,
} from './support/organizer-wizard';
import { addTable, dropBeerOnTable, pointerDrag } from './support/board';

// quickstart.md scenario 12 / spec.md US12 (FR-039): the organizer removes a judge from a live
// table via the dashboard -> that judge's own session ejects immediately (live `JudgeRemoved` hub
// event), a subsequent request from that session against the table 404s (the membership guard
// that starts rejecting the removed judge the instant RemovedAt is set), and their
// already-submitted evaluation from before the removal stays in the organizer's audit
// drill-down. A two-sample table lets one pass exercise both halves of the scenario: judge A
// submits the first sample for real, then leaves an in-progress (unsubmitted) draft on the second
// -- that's the state they're in when removed.
//
// Judge A is mid-sheet on the *second* sample at removal time, so the ejection path exercised here
// is evaluation-sheet.component.ts's handleJudgeRemovedEvent/handleEjected -- not
// judge-table-order.component.ts's (already threading tableName through correctly). If the banner
// below is missing the table name, that's a real regression in the evaluation-sheet ejection path,
// not a flake to work around.

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

const FIXTURE_PATH = path.resolve(__dirname, 'fixtures/tables-assignment.xlsx');

// Same two entries us6/us7/us8/us11 reuse from this fixture, neither of which collides with a
// fresh @birrapoint.local judge email -- no COI/BOS interaction to account for here, just two
// distinct beers for one table.
const FIRST_STYLE_CODE = '1A';
const SECOND_STYLE_CODE = '20C';

interface ScoreSet {
  aroma: number;
  appearance: number;
  flavor: number;
  mouthfeel: number;
  overall: number;
}

// Section caps (Aroma 12 / Appearance 3 / Flavor 20 / Mouthfeel 5 / Overall 10, FR-023).
const JUDGE_A_FIRST_SCORES: ScoreSet = {
  aroma: 8,
  appearance: 2,
  flavor: 15,
  mouthfeel: 4,
  overall: 7,
};
const JUDGE_A_FIRST_TOTAL = Object.values(JUDGE_A_FIRST_SCORES).reduce(
  (sum, score) => sum + score,
  0,
); // 36

// Never submitted -- this is the in-progress draft left on the second sample at the moment of
// removal. Only needs to be a valid, fillable form; its total is never asserted.
const JUDGE_A_SECOND_SCORES: ScoreSet = {
  aroma: 5,
  appearance: 1,
  flavor: 10,
  mouthfeel: 2,
  overall: 5,
};

interface SectionInput {
  legend: string;
  score: number;
  comment: string;
}

function buildSections(scores: ScoreSet, tag: string): SectionInput[] {
  return [
    {
      legend: 'Aroma',
      score: scores.aroma,
      comment: `${tag} aroma note, long enough to satisfy the minimum comment length rule.`,
    },
    {
      legend: 'Apariencia',
      score: scores.appearance,
      comment: `${tag} appearance note, long enough to satisfy the minimum length rule.`,
    },
    {
      legend: 'Sabor',
      score: scores.flavor,
      comment: `${tag} flavor note, long enough to satisfy the minimum comment length rule.`,
    },
    {
      legend: 'Sensación en boca',
      score: scores.mouthfeel,
      comment: `${tag} mouthfeel note, long enough to satisfy the minimum length rule.`,
    },
    {
      legend: 'Impresión general',
      score: scores.overall,
      comment: `${tag} overall note, long enough to satisfy the minimum length rule.`,
    },
  ];
}

interface SubmitEvaluationResponseBody {
  evaluationId: string;
  status: 'Confirmed' | 'PendingConsensus';
  total: number;
  discrepancy: unknown;
}

function uniqueCompetitionName(): string {
  return `E2E Removal Comp ${Date.now()}-${crypto.randomUUID()}`;
}

function beerToken(scope: Page | Locator, blindCode: string): Locator {
  return scope.getByRole('button', { name: `Beer ${blindCode} — view details`, exact: true });
}

function judgeSeat(scope: Page | Locator, displayName: string): Locator {
  return scope.getByRole('button', { name: `Judge ${displayName} — view details`, exact: true });
}

function mesaCard(page: Page, name: string): Locator {
  return page
    .locator('article.mesa-card')
    .filter({ has: page.getByRole('heading', { level: 3, name, exact: true }) });
}

// Mirrors us8/us11's advanceCompetitionState: drives the real dashboard advance-state control
// (FR-051) rather than a token-capture workaround.
function competitionRow(page: Page, name: string): Locator {
  return page.locator('li.competition-list-row').filter({ hasText: name });
}

async function advanceCompetitionState(
  page: Page,
  competitionName: string,
  actionLabel: string,
): Promise<void> {
  const row = competitionRow(page, competitionName);
  await row.getByRole('button', { name: actionLabel, exact: true }).click();

  const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
  await expect(dialog).toBeVisible();
  await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
  await expect(dialog).not.toBeVisible();
}

// Mirrors us6/us8/us11's readTemporaryPasswordFromInvitation: SendInvitationHandler resets the
// invited judge's Keycloak password unconditionally on every call, including when the account was
// pre-provisioned (createJudgeUser below, purely to get the JUDGE realm role assigned) -- so the
// only reliable current password is the one actually delivered via email.
async function readTemporaryPasswordFromInvitation(
  request: Page['request'],
  email: string,
): Promise<string> {
  const message = await waitForMailpitMessageTo(request, email);
  const detail = await fetchMailpitMessageDetail(request, message.ID);
  const match = /Your temporary password is: \*([^*]+)\*/.exec(detail.Text);
  if (!match) {
    throw new Error(`Could not find a temporary password in the invitation email to ${email}.`);
  }
  return match[1];
}

// Mirrors us8/us11's sectionFieldset.
function sectionFieldset(page: Page, legend: string): Locator {
  return page
    .locator('fieldset.evaluation-section')
    .filter({ has: page.locator('legend', { hasText: legend }) });
}

// Session 2026-09-21: the sheet is no longer a gated linear wizard — each section is reached by
// clicking its own name in the free-navigation nav bar, in any order, then Resumen to reach the
// submit action (mirrors judge behaviour after the redesign).
async function fillEvaluationForm(page: Page, sections: SectionInput[]): Promise<void> {
  for (const section of sections) {
    await page.getByRole('button', { name: section.legend }).click();
    const fieldset = sectionFieldset(page, section.legend);
    await fieldset.getByLabel('Puntuación').fill(String(section.score));
    await fieldset.getByLabel('Comentario').fill(section.comment);
  }
  await page.getByRole('button', { name: 'Resumen' }).click();
}

interface TableJudgeBody {
  id: string;
  email: string;
  displayName: string;
}

interface TableSummaryBody {
  id: string;
  name: string;
  judges: TableJudgeBody[];
}

// Navigates the organizer to the live monitoring dashboard (US9) and resolves judge A's real
// Judge.Id off the dashboard's own GET /tables response -- the DOM alone never exposes it, only
// email/displayName (and displayName is unreliable to key off here: JudgeResolver backfills it
// from the Keycloak profile name on first login, so once judge A has actually authenticated their
// row shows "Test Judge", not the email-derived name used to drag them onto the table earlier).
async function loadMonitorAndFindJudgeId(
  page: Page,
  competitionId: string,
  tableId: string,
  judgeEmail: string,
): Promise<string> {
  const [response] = await Promise.all([
    page.waitForResponse(
      (r) =>
        r.request().method() === 'GET' &&
        new RegExp(`/api/v1/competitions/${competitionId}/tables$`).test(new URL(r.url()).pathname),
    ),
    page.goto(`/organizer/competitions/${competitionId}/monitor`),
  ]);
  const tables = (await response.json()) as TableSummaryBody[];
  const table = tables.find((t) => t.id === tableId);
  const judge = table?.judges.find((j) => j.email === judgeEmail);
  if (!judge) {
    throw new Error(
      `Judge ${judgeEmail} not found on table ${tableId} in the dashboard's tables response.`,
    );
  }
  return judge.id;
}

function tableProgressRow(page: Page, tableId: string): Locator {
  return page.locator(`li.table-progress-row[data-table-id="${tableId}"]`);
}

function dashboardJudgeRow(page: Page, tableId: string, judgeId: string): Locator {
  return tableProgressRow(page, tableId).locator(`li.judge-row[data-judge-id="${judgeId}"]`);
}

async function removeJudgeViaDashboard(
  page: Page,
  tableId: string,
  judgeId: string,
): Promise<void> {
  await dashboardJudgeRow(page, tableId, judgeId).getByRole('button', { name: 'Remove' }).click();

  const dialog = page.getByRole('alertdialog', { name: 'Confirm remove judge' });
  await expect(dialog).toBeVisible();
  await dialog.getByRole('button', { name: 'Confirm remove judge' }).click();
  await expect(dialog).not.toBeVisible();
}

test.describe('US12 — live judge removal', () => {
  let judgeA: ProvisionedJudge;
  let judgeB: ProvisionedJudge;

  test.beforeAll(async () => {
    // Provisioned purely to get the JUDGE realm role assigned before the organizer's own
    // "Register judges" flow runs against these emails -- see us6/us8/us11's identical note
    // (Features/Judges/SendInvitationHandler never assigns a realm role to a freshly-created
    // Keycloak user).
    const suffix = `${Date.now()}-${crypto.randomUUID()}`;
    judgeA = await createJudgeUser(`us12-judge-a-${suffix}@birrapoint.local`);
    judgeB = await createJudgeUser(`us12-judge-b-${suffix}@birrapoint.local`);
  });

  test.afterAll(async () => {
    if (judgeA?.id) {
      await deleteUser(judgeA.id);
    }
    if (judgeB?.id) {
      await deleteUser(judgeB.id);
    }
  });

  test('organizer removing a judge from a live table ejects that session instantly, 404s their next request, and keeps their submitted evaluation in the audit trail', async ({
    page,
    browser,
  }) => {
    // Full organizer setup + one real Keycloak-authenticated judge session + submit/draft/remove
    // cycles comfortably exceeds Playwright's 30s default.
    test.setTimeout(150_000);

    // --- Organizer: create competition, import entries, consolidate, register both judges, one
    // table with two samples assigned to both judges ---
    await goToLogin(page);
    await submitKeycloakLogin(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);
    await page.waitForURL('**/organizer/dashboard');

    const competitionName = uniqueCompetitionName();
    const competitionId = await createCompetition(page, competitionName);

    // Beer import is wizard step 4; the fixture's rows all declare this category and use the
    // three styles below, so it has to exist and own them before any row can be Valid
    // (FR-052/FR-053).
    await defineCategory(page, competitionId, 'Estilos clásicos', ['21A', '20C', '1A']);
    await importEntries(page, competitionId, FIXTURE_PATH, 3);
    await expect(page.getByText('Importadas: 3.')).toBeVisible();

    const firstBlindCode = await blindCodeForStyle(page, competitionId, FIRST_STYLE_CODE);
    const secondBlindCode = await blindCodeForStyle(page, competitionId, SECOND_STYLE_CODE);

    await page.goto(`/organizer/competitions/${competitionId}/judges`);
    await expect(page.getByRole('heading', { name: 'Judge management' })).toBeVisible();

    await page
      .getByLabel('Judge emails (one per line, or comma-separated)')
      .fill([judgeA.email, judgeB.email].join('\n'));
    await page.getByRole('button', { name: 'Register judges' }).click();

    const report = page.locator('div[aria-label="Registration report"]');
    await expect(report).toBeVisible();
    await expect(report.getByText(judgeA.email, { exact: true })).toBeVisible();
    await expect(report.getByText(judgeB.email, { exact: true })).toBeVisible();

    // Invitations are sent by the explicit notify action, not by registering (FR-059).
    await notifyJudges(page);

    const judgeATempPassword = await readTemporaryPasswordFromInvitation(
      page.request,
      judgeA.email,
    );

    await page.goto(`/organizer/competitions/${competitionId}/tables`);
    await expect(page.getByRole('heading', { name: 'Table management' })).toBeVisible();

    await addTable(page, 'Mesa 1');
    const mesa1 = mesaCard(page, 'Mesa 1');
    await expect(mesa1).toBeVisible();

    const mesa1Id = await mesa1.getAttribute('data-table-id');
    if (!mesa1Id) {
      throw new Error('Table id missing from data-table-id attribute.');
    }
    const mesa1Beers = page.locator(`#beers-${mesa1Id}`);
    const mesa1Judges = page.locator(`#judges-${mesa1Id}`);

    await dropBeerOnTable(page, firstBlindCode, mesa1Beers);
    await expect(beerToken(mesa1Beers, firstBlindCode)).toBeVisible();
    await dropBeerOnTable(page, secondBlindCode, mesa1Beers);
    await expect(beerToken(mesa1Beers, secondBlindCode)).toBeVisible();

    // Pre-login, each judge's displayName is the local part of their (unique) email --
    // JudgeResolver only backfills it to the Keycloak profile name ("Test Judge" for both, since
    // createJudgeUser hardcodes it) once a judge actually authenticates (us6/us11's note). Judge B
    // never logs in in this scenario, so its dashboard row keeps this name throughout -- used
    // below to prove the removal only affected judge A.
    const judgeADisplayName = judgeA.email.slice(0, judgeA.email.indexOf('@'));
    const judgeBDisplayName = judgeB.email.slice(0, judgeB.email.indexOf('@'));

    await pointerDrag(page, judgeSeat(page, judgeADisplayName), mesa1Judges);
    await expect(judgeSeat(mesa1Judges, judgeADisplayName)).toBeVisible();
    await pointerDrag(page, judgeSeat(page, judgeBDisplayName), mesa1Judges);
    await expect(judgeSeat(mesa1Judges, judgeBDisplayName)).toBeVisible();

    // --- Draft -> Active -> InEvaluation: POST .../evaluations requires InEvaluation specifically
    // (not just Active), per contracts/rest-api.md's Judge workspace table ---
    await setRegistrationWindow(page, competitionId);
    await page.goto('/organizer/dashboard');
    await advanceCompetitionState(page, competitionName, 'Publicar');
    await expect(competitionRow(page, competitionName).locator('.badge')).toHaveText('Active');
    await advanceCompetitionState(page, competitionName, 'Start evaluation');
    await expect(competitionRow(page, competitionName).locator('.badge')).toHaveText(
      'InEvaluation',
    );

    // --- Judge A: real session. Submits the first sample for real, then leaves an in-progress
    // (unsubmitted) draft on the second -- that's the state they're in when the organizer removes
    // them below ---
    const contextA = await browser.newContext();
    const pageA = await contextA.newPage();

    try {
      await loginAsJudge(pageA, judgeA.email, judgeATempPassword);

      const tableLinkA = pageA.getByRole('link', { name: new RegExp('Mesa 1') });
      await expect(tableLinkA).toContainText('Orden sin fijar');
      await tableLinkA.click();
      await pageA.waitForURL(`**/judge/tables/${mesa1Id}`);

      await expect(pageA.locator('li.sample-row')).toHaveCount(2);

      // Fixing the order itself isn't what this scenario is testing (covered by
      // us6-order.spec.ts) -- fix as-is.
      await pageA.getByRole('button', { name: 'Fijar orden' }).click();
      const fixDialog = pageA.getByRole('alertdialog', { name: 'Confirmar fijar orden' });
      await expect(fixDialog).toBeVisible();
      await fixDialog.getByRole('button', { name: 'Confirmar fijar orden' }).click();
      await expect(pageA.locator('p.order-status--fixed')).toBeVisible();

      // --- Sample 1: fill and submit for real -- this is the evaluation that must survive the
      // removal in the organizer's audit drill-down ---
      const evaluateLinkFirst = pageA.locator('a.evaluate-action');
      await expect(evaluateLinkFirst).toHaveCount(1);
      await evaluateLinkFirst.click();

      await pageA.waitForURL(/\/judge\/tables\/[0-9a-fA-F-]+\/samples\/[0-9a-fA-F-]+$/);
      const evaluatedFirstBlindCode = (await pageA.locator('h1').innerText()).trim();
      expect([firstBlindCode, secondBlindCode]).toContain(evaluatedFirstBlindCode);

      await fillEvaluationForm(pageA, buildSections(JUDGE_A_FIRST_SCORES, 'Judge A first'));

      const [submitResponseA] = await Promise.all([
        pageA.waitForResponse(
          (response) =>
            response.request().method() === 'POST' &&
            /\/api\/v1\/me\/tables\/.+\/evaluations$/.test(new URL(response.url()).pathname),
        ),
        pageA.getByRole('button', { name: 'Enviar evaluación' }).click(),
      ]);
      expect(submitResponseA.status()).toBe(201);
      const submitBodyA = (await submitResponseA.json()) as SubmitEvaluationResponseBody;
      expect(submitBodyA.total).toBe(JUDGE_A_FIRST_TOTAL);
      expect(submitBodyA.status).toBe('Confirmed');

      await pageA.waitForURL(`**/judge/tables/${mesa1Id}`);

      // --- Sample 2: fill but never submit -- the in-progress draft at removal time. This is
      // deliberately left on the *evaluation sheet* (not navigated back to the table view), so
      // the removal below is detected and handled by evaluation-sheet.component.ts's own
      // JudgeRemoved listener, not judge-table-order.component.ts's ---
      const evaluateLinkSecond = pageA.locator('a.evaluate-action');
      await expect(evaluateLinkSecond).toHaveCount(1);
      await evaluateLinkSecond.click();

      await pageA.waitForURL(/\/judge\/tables\/[0-9a-fA-F-]+\/samples\/[0-9a-fA-F-]+$/);
      const evaluatedSecondBlindCode = (await pageA.locator('h1').innerText()).trim();
      expect(evaluatedSecondBlindCode).not.toBe(evaluatedFirstBlindCode);
      expect([firstBlindCode, secondBlindCode]).toContain(evaluatedSecondBlindCode);

      const secondSections = buildSections(JUDGE_A_SECOND_SCORES, 'Judge A second');
      await fillEvaluationForm(pageA, secondSections);

      // The in-progress draft (debounced write, SC-003/FR-026) must have reached Dexie before the
      // removal below.
      await waitForDraftWithComments(
        pageA,
        secondSections.map((section) => section.comment),
      );

      // --- Organizer: open the live monitoring dashboard, resolve judge A's real Judge.Id off its
      // own GET /tables response ---
      const judgeAId = await loadMonitorAndFindJudgeId(page, competitionId, mesa1Id, judgeA.email);
      await expect(dashboardJudgeRow(page, mesa1Id, judgeAId)).toBeVisible();

      // --- The actual removal: a real UI action (Remove -> confirm) while judge A's session is
      // still open mid-draft on sample 2. Captures two effects of that one action: the removal
      // PUT itself (200, ADR-0030), and judge A's own live-JudgeRemoved-triggered re-check of
      // table membership
      // (GET .../samples -- 404, FR-039's "subsequent request 404s") ---
      const [removalResponse, samplesRecheckResponse] = await Promise.all([
        page.waitForResponse(
          (response) =>
            response.request().method() === 'PUT' &&
            new RegExp(`/api/v1/competitions/.+/tables/${mesa1Id}$`).test(
              new URL(response.url()).pathname,
            ),
        ),
        pageA.waitForResponse(
          (response) =>
            response.request().method() === 'GET' &&
            new RegExp(`/api/v1/me/tables/${mesa1Id}/samples$`).test(
              new URL(response.url()).pathname,
            ),
          { timeout: 5_000 },
        ),
        removeJudgeViaDashboard(page, mesa1Id, judgeAId),
      ]);
      expect(removalResponse.status()).toBe(200);
      expect(samplesRecheckResponse.status()).toBe(404);

      // --- Judge A's live session ejects within the realtime propagation budget: no manual
      // reload/navigation, lands on /judge/tables with a banner naming the actual table (not the
      // generic "a table" fallback). A slightly looser bound than the pure ≤1s hub-propagation
      // budget (FR-021/FR-037's convention elsewhere) because this path also does one extra HTTP
      // round trip (the membership re-check above) before navigating -- still tight enough to
      // catch a real regression, not generous enough to mask one. ---
      await pageA.waitForURL('**/judge/tables', { timeout: 3_000 });
      const ejectionBanner = pageA.locator('p.ejection-banner');
      await expect(ejectionBanner).toBeVisible();
      await expect(ejectionBanner).toContainText('El organizador te ha eliminado de Mesa 1.');

      // --- Organizer's dashboard: judge A's row is gone, judge B's stays -- the removal only
      // affected the targeted judge, and required no refetch to reflect (the dashboard
      // applies the PUT response, ADR-0030) ---
      await expect(dashboardJudgeRow(page, mesa1Id, judgeAId)).toHaveCount(0);
      await expect(tableProgressRow(page, mesa1Id)).toContainText(judgeBDisplayName);

      // --- Judge A's already-submitted first evaluation stays in the organizer's audit
      // drill-down, untouched by the removal ---
      await page.getByRole('button', { name: evaluatedFirstBlindCode, exact: true }).click();

      const drillDown = page.locator('section.drill-down');
      await expect(drillDown).toBeVisible();
      await expect(
        drillDown.getByRole('heading', { level: 2, name: evaluatedFirstBlindCode }),
      ).toBeVisible();
      await expect(drillDown).toContainText(`Total: ${JUDGE_A_FIRST_TOTAL}`);
      await expect(drillDown).toContainText(
        'Judge A first flavor note, long enough to satisfy the minimum comment length rule.',
      );
    } finally {
      await contextA.close();
    }
  });
});

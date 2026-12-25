import path from 'node:path';
import { test, expect, Page, Locator } from '@playwright/test';
import { createJudgeUser, deleteUser, ProvisionedJudge } from './support/keycloak-admin';
import { goToLogin, submitKeycloakLogin, loginAsJudge } from './support/auth';
import { waitForMailpitMessageTo, fetchMailpitMessageDetail } from './support/mailpit';
import {
  createCompetition,
  blindCodeForStyle,
  defineCategory,
  importEntries,
  notifyJudges,
  setRegistrationWindow,
} from './support/organizer-wizard';
import { addTable, dropBeerOnTable, pointerDrag } from './support/board';

// quickstart.md scenario 9 / spec.md US9 (FR-037/FR-038): with the organizer dashboard's live
// monitoring view already open, a judge's evaluation submission updates that table's progress
// count within 1s with no page reload/navigation, and the organizer can open any evaluated
// sample from the dashboard to read every submitted evaluation in read-only mode (plain text,
// no form controls). Also incidentally proves the TableOrderFixed live note (FR-021's dashboard
// counterpart) since fixing order happens with the monitor page already open, for the same
// no-reload reason.

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

const FIXTURE_PATH = path.resolve(__dirname, 'fixtures/tables-assignment.xlsx');

// Same fixture as us6/us7/us8's "neutral"/"bos" entries: neither owning participant matches this
// spec's freshly-provisioned judge email, so there's no COI/BOS interaction to account for.
const NEUTRAL_STYLE_CODE = '1A';
const BOS_STYLE_CODE = '20C';

// createJudgeUser hardcodes firstName "Test"/lastName "Judge" (see support/keycloak-admin.ts) and
// JudgeResolver backfills Judge.DisplayName from the Keycloak token's `name` claim on first login
// -- deterministic across runs, so this is safe to assert exactly rather than just a pattern.
const JUDGE_DISPLAY_NAME = 'Test Judge';

const SECTIONS = [
  { legend: 'Aroma', score: 9, comment: 'Light citrus hop aroma with a faint malt sweetness.' },
  { legend: 'Apariencia', score: 3, comment: 'Pale straw color, tight white head, good clarity.' },
  { legend: 'Sabor', score: 16, comment: 'Crisp bitterness balanced by a clean malt finish.' },
  {
    legend: 'Sensación en boca',
    score: 4,
    comment: 'Light-medium body with brisk carbonation throughout.',
  },
  {
    legend: 'Impresión general',
    score: 7,
    comment: 'Solid, sessionable example of the style overall.',
  },
] as const;
const TOTAL = SECTIONS.reduce((sum, section) => sum + section.score, 0);

function uniqueCompetitionName(): string {
  return `E2E Dashboard Live Comp ${Date.now()}-${crypto.randomUUID()}`;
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

// Mirrors us8's advanceCompetitionState: drives the real dashboard advance-state control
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

// Mirrors us6/us8's readTemporaryPasswordFromInvitation: SendInvitationHandler resets the invited
// judge's Keycloak password unconditionally on every call, including when the account was
// pre-provisioned (createJudgeUser below, purely to get the JUDGE realm role assigned) — so the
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

function sectionFieldset(page: Page, legend: string): Locator {
  return page
    .locator('fieldset.evaluation-section')
    .filter({ has: page.locator('legend', { hasText: legend }) });
}

// Session 2026-09-21: the sheet is no longer a gated linear wizard — each section is reached by
// clicking its own name in the free-navigation nav bar, in any order, then Resumen to reach the
// submit action (mirrors judge behaviour after the redesign).
async function fillEvaluationForm(page: Page): Promise<void> {
  for (const section of SECTIONS) {
    await page.getByRole('button', { name: section.legend }).click();
    const fieldset = sectionFieldset(page, section.legend);
    await fieldset.getByLabel('Puntuación').fill(String(section.score));
    await fieldset.getByLabel('Comentario').fill(section.comment);
  }
  await page.getByRole('button', { name: 'Resumen' }).click();
}

test.describe('US9 — live organizer monitoring dashboard', () => {
  let judge: ProvisionedJudge;

  test.beforeAll(async () => {
    // Provisioned purely to get the JUDGE realm role assigned before the organizer's own
    // "Register judges" flow runs against this same email — see us6/us8's identical note
    // (Features/Judges/SendInvitationHandler never assigns a realm role to a freshly-created
    // Keycloak user).
    judge = await createJudgeUser(
      `us9-judge-${Date.now()}-${crypto.randomUUID()}@birrapoint.local`,
    );
  });

  test.afterAll(async () => {
    if (judge?.id) {
      await deleteUser(judge.id);
    }
  });

  test('dashboard reflects a submitted evaluation within 1s with no reload, and the drill-down shows it read-only', async ({
    page,
    browser,
  }) => {
    // Full organizer setup + a real Keycloak-authenticated judge session + two live-update
    // assertions comfortably exceeds Playwright's 30s default.
    test.setTimeout(120_000);

    // --- Organizer: create competition, import entries, consolidate, register the judge, create
    // one table, assign the judge + two entries onto it ---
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

    const neutralBlindCode = await blindCodeForStyle(page, competitionId, NEUTRAL_STYLE_CODE);
    const bosBlindCode = await blindCodeForStyle(page, competitionId, BOS_STYLE_CODE);

    await page.goto(`/organizer/competitions/${competitionId}/judges`);
    await expect(page.getByRole('heading', { name: 'Judge management' })).toBeVisible();

    await page.getByLabel('Judge emails (one per line, or comma-separated)').fill(judge.email);
    await page.getByRole('button', { name: 'Register judges' }).click();

    const report = page.locator('div[aria-label="Registration report"]');
    await expect(report).toBeVisible();
    await expect(report.getByText(judge.email, { exact: true })).toBeVisible();

    // Invitations are sent by the explicit notify action, not by registering (FR-059).
    await notifyJudges(page);

    const judgeTempPassword = await readTemporaryPasswordFromInvitation(page.request, judge.email);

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

    await dropBeerOnTable(page, neutralBlindCode, mesa1Beers);
    await expect(beerToken(mesa1Beers, neutralBlindCode)).toBeVisible();
    await dropBeerOnTable(page, bosBlindCode, mesa1Beers);
    await expect(beerToken(mesa1Beers, bosBlindCode)).toBeVisible();

    const judgeDisplayNameSeat = judge.email.slice(0, judge.email.indexOf('@'));
    await pointerDrag(page, judgeSeat(page, judgeDisplayNameSeat), mesa1Judges);
    await expect(judgeSeat(mesa1Judges, judgeDisplayNameSeat)).toBeVisible();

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

    // --- Judge: independent browser context/session, real forced-password-change login. Order is
    // deliberately NOT fixed yet -- the organizer's monitor page below must already be open and
    // hub-connected to observe the TableOrderFixed live note, since GetProgressQuery's initial
    // payload (src/Modules/BirraPoint.Judging/Monitoring/GetProgress/Response.cs) carries no
    // order-fixed information at all; that note is populated purely from the live hub event. ---
    const judgeContext = await browser.newContext();
    const judgePage = await judgeContext.newPage();

    try {
      await loginAsJudge(judgePage, judge.email, judgeTempPassword);

      const tableLink = judgePage.getByRole('link', { name: new RegExp('Mesa 1') });
      await expect(tableLink).toContainText('Orden sin fijar');
      await tableLink.click();
      await judgePage.waitForURL(`**/judge/tables/${mesa1Id}`);
      await expect(judgePage.locator('li.sample-row')).toHaveCount(2);

      // --- Organizer: navigate via the dashboard list (Acceptance Scenario for US13's routing,
      // reused here) rather than a direct goto, proving destination() really does route an
      // InEvaluation competition straight to the monitor screen ---
      await page.goto('/organizer/dashboard');
      await competitionRow(page, competitionName).locator('a.competition-list-item').click();
      await page.waitForURL(new RegExp(`/organizer/competitions/${competitionId}/monitor$`));

      const tableRow = page.locator(`li.table-progress-row[data-table-id="${mesa1Id}"]`);
      await expect(tableRow).toBeVisible();
      await expect(tableRow.locator('.table-progress-count')).toHaveText('0 / 2 (0%)');
      await expect(tableRow.locator('.badge')).toHaveClass(/badge--open/);
      await expect(tableRow.locator('.order-fixed-note')).toHaveCount(0);

      // --- Judge fixes the order with the organizer's monitor page already open ---
      await judgePage.getByRole('button', { name: 'Fijar orden' }).click();
      const fixDialog = judgePage.getByRole('alertdialog', { name: 'Confirmar fijar orden' });
      await expect(fixDialog).toBeVisible();
      await fixDialog.getByRole('button', { name: 'Confirmar fijar orden' }).click();
      await expect(judgePage.locator('p.order-status--fixed')).toBeVisible();

      // Live TableOrderFixed propagation on the already-open, non-reloaded organizer page —
      // Playwright's own auto-retry within the 1000ms timeout is the ≤1s proof (same technique
      // us6-order.spec.ts uses for the judge-to-judge propagation case).
      const orderFixedNote = tableRow.locator('.order-fixed-note');
      await expect(orderFixedNote).toBeVisible({ timeout: 1000 });
      await expect(orderFixedNote).toHaveText(`Order fixed by ${JUDGE_DISPLAY_NAME}.`);

      // --- Judge evaluates the first sample in fixed order and submits ---
      const evaluateLink = judgePage.locator('a.evaluate-action');
      await expect(evaluateLink).toHaveCount(1);
      await evaluateLink.click();

      await judgePage.waitForURL(/\/judge\/tables\/[0-9a-fA-F-]+\/samples\/[0-9a-fA-F-]+$/);
      const submittedBlindCode = (await judgePage.locator('h1').innerText()).trim();
      expect([neutralBlindCode, bosBlindCode]).toContain(submittedBlindCode);

      await fillEvaluationForm(judgePage);

      const [submitResponse] = await Promise.all([
        judgePage.waitForResponse(
          (response) =>
            response.request().method() === 'POST' &&
            /\/api\/v1\/me\/tables\/.+\/evaluations$/.test(new URL(response.url()).pathname),
        ),
        judgePage.getByRole('button', { name: 'Enviar evaluación' }).click(),
      ]);
      expect(submitResponse.status()).toBe(201);
      const submitBody = (await submitResponse.json()) as { evaluationId: string; total: number };
      expect(submitBody.total).toBe(TOTAL);

      // --- FR-037: the organizer's already-open, non-reloaded monitor page reflects the completed
      // evaluation within 1s -- no page.reload()/goto() anywhere in this assertion path, that
      // would defeat the point of the test ---
      await expect(tableRow.locator('.table-progress-count')).toHaveText('1 / 2 (50%)', {
        timeout: 1000,
      });

      // --- FR-038 Acceptance Scenario 2: opening the evaluated sample from the dashboard shows its
      // submitted evaluation in read-only mode ---
      await tableRow.locator(`button[data-entry-id]`, { hasText: submittedBlindCode }).click();

      const drillDown = page.locator(`section[aria-label="Evaluations for ${submittedBlindCode}"]`);
      await expect(drillDown).toBeVisible();
      await expect(drillDown.locator('.consolidated-mean')).toHaveText(
        'Consolidated mean: not yet closed',
      );

      const auditArticle = drillDown.locator('article.evaluation-audit');
      await expect(auditArticle).toHaveCount(1);
      await expect(auditArticle.locator('h3')).toHaveText(JUDGE_DISPLAY_NAME);

      const dtToScoreComment: Record<string, { score: number; comment: string }> = {
        Aroma: { score: SECTIONS[0].score, comment: SECTIONS[0].comment },
        Appearance: { score: SECTIONS[1].score, comment: SECTIONS[1].comment },
        Flavor: { score: SECTIONS[2].score, comment: SECTIONS[2].comment },
        Mouthfeel: { score: SECTIONS[3].score, comment: SECTIONS[3].comment },
        Overall: { score: SECTIONS[4].score, comment: SECTIONS[4].comment },
      };
      for (const [dtLabel, { score, comment }] of Object.entries(dtToScoreComment)) {
        const dd = auditArticle
          .locator('dl')
          .locator('dt', { hasText: dtLabel })
          .locator('xpath=following-sibling::dd[1]');
        await expect(dd).toHaveText(`${score} — ${comment}`);
      }
      await expect(auditArticle.locator('.evaluation-total')).toHaveText(`Total: ${TOTAL}`);

      // Read-only proof: no form controls anywhere inside the drill-down section (FR-038).
      await expect(drillDown.locator('input, textarea')).toHaveCount(0);

      const closeDrillDownButton = drillDown.getByRole('button', { name: 'Close', exact: true });
      await closeDrillDownButton.click();
      await expect(drillDown).not.toBeVisible();
    } finally {
      await judgeContext.close();
    }
  });
});

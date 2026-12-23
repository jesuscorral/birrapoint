import path from 'node:path';
import { test, expect, Page, Locator, Request } from '@playwright/test';
import { createJudgeUser, deleteUser, ProvisionedJudge } from './support/keycloak-admin';
import { goToLogin, submitKeycloakLogin, loginAsJudge } from './support/auth';
import { waitForMailpitMessageTo, fetchMailpitMessageDetail } from './support/mailpit';
import { waitForDraftWithComments, waitForOutboxEmpty } from './support/offline';
import {
  createCompetition,
  blindCodeForStyle,
  defineCategory,
  importEntries,
  notifyJudges,
  setRegistrationWindow,
} from './support/organizer-wizard';
import { addTable, dropBeerOnTable, pointerDrag } from './support/board';

// quickstart.md scenario 7 / spec.md US7 (FR-022/FR-023/FR-025/FR-026/FR-027, SC-003): a judge
// fills the five-section evaluation sheet, loses connectivity mid-sheet, restarts, and regains
// connectivity — the draft must survive the restart and exactly one evaluation must reach the
// server once the outbox replays.
//
// Harness note on "restart page" (read before touching the offline dance below): a literal
// Playwright `page.reload()` while `context.setOffline(true)` is in effect empirically does NOT
// work against this suite's dev-mode server. Verified directly: `npm start` (ng serve,
// what playwright.config.ts's webServer runs) answers every request — including `GET /` — with
// `Cache-Control: no-cache`, and the app's own service worker is deliberately disabled outside
// production builds (`provideServiceWorker(..., { enabled: !isDevMode() })`,
// src/Birrapoint.Web/src/app/app.config.ts) — neither gives Chromium anything to serve the document from
// once the network is actually cut, so `page.reload()` there throws
// `net::ERR_INTERNET_DISCONNECTED` unconditionally, regardless of anything the app itself does.
// That's a property of running E2E against the dev server (shared by every other spec in this
// suite), not something this task's scope can or should fix by changing the global Playwright
// webServer to a production build.
//
// The achievable, still-meaningful equivalent inside this harness is `page.goBack()` then
// `page.goForward()`: pure client-side (History API/`popstate`) navigation that Angular's Router
// handles entirely in-document (no network request at all, so it isn't blocked by
// `context.setOffline`), and — critically — genuinely destroys and reconstructs
// EvaluationSheetComponent (the table-order view, a different route/component, sits in
// between), exercising exactly the code path a real restart would: the constructor re-running
// `SyncService.loadDraft()` against Dexie. That's the part of "restart while offline, draft
// intact" this spec can actually prove in-process; a true cold full-reload-while-offline proof
// would need a production build with the service worker enabled, which is out of this task's
// scope (see final report).
//
// Defect found and fixed while wiring this up (small, targeted, in evaluation-sheet.component.ts
// only): EvaluationSheetComponent.loadSample() had no offline fallback at all. Rendering the form
// (and the style panel, and the "already evaluated" notice) is gated on a live GET
// /me/tables/{tableId}/samples succeeding on every mount — including the `goBack()`/`goForward()`
// "restart" below, still offline. Without a fix, that fetch fails (status 0), `loadError()` gets
// set, and the template's `@if (!loadError() && sample(); ...)` never renders the form at all —
// only a network-error alert — even though the Dexie-backed draft itself loaded correctly
// underneath. See the fix's own comment in evaluation-sheet.component.ts for the exact change
// (cache the last successfully-fetched sample per beerEntryId, fall back to it only on a genuine
// connectivity failure).
const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

const FIXTURE_PATH = path.resolve(__dirname, 'fixtures/tables-assignment.xlsx');

// Same fixture/styles as us6-order.spec.ts's "neutral" pair: two distinct-style entries whose
// owning participants don't match this spec's freshly-provisioned judge email, so there's no
// COI/BOS interaction to account for — this spec's only concern is the offline dance on one of
// the two samples.
const STYLE_CODE_A = '1A';
const STYLE_CODE_B = '20C';

const EVALUATION_SECTIONS = [
  { legend: 'Aroma', score: 10, comment: 'Citrus and pine hop aroma, moderate intensity.' },
  { legend: 'Apariencia', score: 2, comment: 'Deep golden, persistent white head, brilliant.' },
  { legend: 'Sabor', score: 15, comment: 'Balanced malt backbone with resinous hop finish.' },
  {
    legend: 'Sensación en boca',
    score: 4,
    comment: 'Medium body, lively carbonation, dry finish.',
  },
  {
    legend: 'Impresión general',
    score: 8,
    comment: 'A clean, well-executed example of the style.',
  },
] as const;

function uniqueCompetitionName(): string {
  return `E2E Offline Comp ${Date.now()}-${crypto.randomUUID()}`;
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

// Mirrors us13-dashboard.spec.ts's advanceCompetitionState: drives the real dashboard
// advance-state control (FR-051) rather than a token-capture workaround.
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

// Mirrors us6-order.spec.ts's readTemporaryPasswordFromInvitation: SendInvitationHandler resets
// the invited judge's Keycloak password unconditionally on every call, including when the account
// was pre-provisioned (createJudgeUser below, purely to get the JUDGE realm role assigned) — so
// the only reliable current password is the one actually delivered via email.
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
  for (const section of EVALUATION_SECTIONS) {
    await page.getByRole('button', { name: section.legend }).click();
    const fieldset = sectionFieldset(page, section.legend);
    await fieldset.getByLabel('Puntuación').fill(String(section.score));
    await fieldset.getByLabel('Comentario').fill(section.comment);
  }
  await page.getByRole('button', { name: 'Resumen' }).click();
}

// Right after fillEvaluationForm(), the wizard has already landed on the review step (no
// fieldsets/inputs left in the DOM) -- verify the read-only summary shows exactly what was typed.
async function expectReviewStepMatches(page: Page): Promise<void> {
  for (const section of EVALUATION_SECTIONS) {
    const row = page.locator('.review-row').filter({ hasText: section.legend });
    await expect(row).toContainText(`${section.score} /`);
    await expect(row).toContainText(section.comment);
  }
}

// After the "restart" below, the component remounts fresh and the section nav bar resets to its
// first section (Apariencia) -- visit each section in turn (same shape as fillEvaluationForm) to
// prove the Dexie-backed draft repopulated every one of them, ending on Resumen so the caller's
// next "Enviar evaluación" click has something to click.
async function expectEvaluationFormIntact(page: Page): Promise<void> {
  for (const section of EVALUATION_SECTIONS) {
    await page.getByRole('button', { name: section.legend }).click();
    const fieldset = sectionFieldset(page, section.legend);
    await expect(fieldset.getByLabel('Puntuación')).toHaveValue(String(section.score));
    await expect(fieldset.getByLabel('Comentario')).toHaveValue(section.comment);
  }
  await page.getByRole('button', { name: 'Resumen' }).click();
}

test.describe('US7 — offline-first validated evaluation sheet', () => {
  let judge: ProvisionedJudge;

  test.beforeAll(async () => {
    // Provisioned purely to get the JUDGE realm role assigned before the organizer's own
    // "Register judges" flow runs against this same email — see us6-order.spec.ts's identical
    // note (Features/Judges/SendInvitationHandler never assigns a realm role to a freshly-created
    // Keycloak user).
    judge = await createJudgeUser(
      `us7-judge-${Date.now()}-${crypto.randomUUID()}@birrapoint.local`,
    );
  });

  test.afterAll(async () => {
    if (judge?.id) {
      await deleteUser(judge.id);
    }
  });

  test(
    'drafts survive an offline restart and exactly one evaluation reaches the server on replay',
    { tag: '@smoke' },
    async ({ page, browser }) => {
      // Full organizer setup + a real Keycloak-authenticated judge session + the offline/online
      // dance comfortably exceeds Playwright's 30s default.
      test.setTimeout(120_000);

      // --- Organizer: create competition, import 2 distinct-style entries, consolidate, register
      // the judge, create one table, assign the judge + both entries onto it ---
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

      const blindCodeA = await blindCodeForStyle(page, competitionId, STYLE_CODE_A);
      const blindCodeB = await blindCodeForStyle(page, competitionId, STYLE_CODE_B);

      await page.goto(`/organizer/competitions/${competitionId}/judges`);
      await expect(page.getByRole('heading', { name: 'Judge management' })).toBeVisible();

      await page.getByLabel('Judge emails (one per line, or comma-separated)').fill(judge.email);
      await page.getByRole('button', { name: 'Register judges' }).click();

      const report = page.locator('div[aria-label="Registration report"]');
      await expect(report).toBeVisible();
      await expect(report.getByText(judge.email, { exact: true })).toBeVisible();

      // Invitations are sent by the explicit notify action, not by registering (FR-059).
      await notifyJudges(page);

      const judgeTempPassword = await readTemporaryPasswordFromInvitation(
        page.request,
        judge.email,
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

      await dropBeerOnTable(page, blindCodeA, mesa1Beers);
      await expect(beerToken(mesa1Beers, blindCodeA)).toBeVisible();

      await dropBeerOnTable(page, blindCodeB, mesa1Beers);
      await expect(beerToken(mesa1Beers, blindCodeB)).toBeVisible();

      const judgeDisplayName = judge.email.slice(0, judge.email.indexOf('@'));
      await pointerDrag(page, judgeSeat(page, judgeDisplayName), mesa1Judges);
      await expect(judgeSeat(mesa1Judges, judgeDisplayName)).toBeVisible();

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

      // --- Judge: independent browser context/session, real forced-password-change login ---
      const judgeContext = await browser.newContext();
      const judgePage = await judgeContext.newPage();

      try {
        await loginAsJudge(judgePage, judge.email, judgeTempPassword);

        const tableLink = judgePage.getByRole('link', { name: new RegExp('Mesa 1') });
        await expect(tableLink).toContainText('Orden sin fijar');
        await tableLink.click();
        await judgePage.waitForURL(`**/judge/tables/${mesa1Id}`);

        await expect(judgePage.locator('li.sample-row')).toHaveCount(2);

        // Fixing the order itself (drag vs. keyboard, which sample ends up first) isn't what this
        // scenario is testing — reordering is already covered by us6-order.spec.ts. Fix as-is.
        await judgePage.getByRole('button', { name: 'Fijar orden' }).click();
        const confirmDialog = judgePage.getByRole('alertdialog', { name: 'Confirmar fijar orden' });
        await expect(confirmDialog).toBeVisible();
        await confirmDialog.getByRole('button', { name: 'Confirmar fijar orden' }).click();
        await expect(judgePage.locator('p.order-status--fixed')).toBeVisible();

        // Exactly one sample is reachable once the order is fixed (FR-022 strict sequencing) — the
        // other shows a Locked badge instead.
        const evaluateLink = judgePage.locator('a.evaluate-action');
        await expect(evaluateLink).toHaveCount(1);
        await expect(judgePage.locator('.badge--locked')).toHaveCount(1);
        await evaluateLink.click();

        await judgePage.waitForURL(/\/judge\/tables\/[0-9a-fA-F-]+\/samples\/[0-9a-fA-F-]+$/);
        const sheetUrl = judgePage.url();
        const evaluatedBlindCode = (await judgePage.locator('h1').innerText()).trim();
        expect([blindCodeA, blindCodeB]).toContain(evaluatedBlindCode);

        // --- Go offline BEFORE filling anything: the sheet must be usable offline from the start,
        // not merely resilient to a mid-fill disconnect ---
        await judgeContext.setOffline(true);

        const offlineBadge = judgePage.locator('p.offline-badge');
        await expect(offlineBadge).toBeVisible();
        await expect(offlineBadge).toContainText('Modo sin conexión');

        await fillEvaluationForm(judgePage);
        await expectReviewStepMatches(judgePage);

        // The final consolidated draft (all 5 sections, debounced write SC-003/FR-026) must have
        // reached Dexie before the "restart" below.
        await waitForDraftWithComments(
          judgePage,
          EVALUATION_SECTIONS.map((section) => section.comment),
        );

        // --- "Restart the page" while still offline (see the harness note at the top of this file
        // for why this is `goBack()`/`goForward()`, a same-document/no-network SPA navigation,
        // rather than a literal `page.reload()`) ---
        await judgePage.goBack();
        await judgePage.goForward();

        await expect(judgePage).toHaveURL(sheetUrl);
        await expect(judgePage.locator('p.offline-badge')).toBeVisible();
        await expect(judgePage.locator('h1')).toHaveText(evaluatedBlindCode);
        await expectEvaluationFormIntact(judgePage);

        // --- Submit while still offline: must be instant/durable, never hang on a network attempt
        // that can't complete ---
        const isEvaluationPost = (request: Request) =>
          request.method() === 'POST' &&
          /\/api\/v1\/me\/tables\/.+\/evaluations$/.test(new URL(request.url()).pathname);
        const evaluationPostRequests: string[] = [];
        const evaluationPostResponses: number[] = [];
        judgePage.on('request', (request) => {
          if (isEvaluationPost(request)) evaluationPostRequests.push(request.url());
        });
        judgePage.on('response', (response) => {
          if (isEvaluationPost(response.request())) evaluationPostResponses.push(response.status());
        });

        await judgePage.getByRole('button', { name: 'Enviar evaluación' }).click();
        await judgePage.waitForURL(`**/judge/tables/${mesa1Id}`, { timeout: 10_000 });
        expect(evaluationPostResponses).toEqual([]); // offline: no network attempt at all yet

        // --- Regain connectivity: the `online` event triggers SyncService.replayOutbox() with no
        // user action (US7 AC5) ---
        await judgeContext.setOffline(false);

        await judgePage.waitForResponse((response) => isEvaluationPost(response.request()), {
          timeout: 10_000,
        });
        // The outbox drains once the server acknowledged the row: no further replay can follow, so
        // the final counts below are stable.
        await waitForOutboxEmpty(judgePage);

        // Exactly one evaluation reached the server for this (judge, sample) pair — the idempotency
        // guarantee (FR-029/R-07) — not zero, not more than one. Requests are counted too: a
        // duplicate replay has already sent its POST by now, but its response may still be pending.
        expect(evaluationPostRequests).toHaveLength(1);
        expect(evaluationPostResponses).toEqual([201]);

        // Now genuinely online: a real full reload is legitimate here, and is what surfaces the
        // reconciled server state (this component never live-updates on evaluation submission).
        await judgePage.reload();
        await expect(judgePage.locator('li.sample-row')).toHaveCount(2);

        const evaluatedRow = judgePage
          .locator('li.sample-row')
          .filter({ hasText: evaluatedBlindCode });
        await expect(evaluatedRow.locator('.badge--done')).toHaveText('Enviada');

        // The other sample is now the next reachable one (FR-022 sequential progression).
        await expect(judgePage.locator('a.evaluate-action')).toHaveCount(1);
        await expect(judgePage.locator('.badge--locked')).toHaveCount(0);
      } finally {
        await judgeContext.close();
      }
    },
  );
});

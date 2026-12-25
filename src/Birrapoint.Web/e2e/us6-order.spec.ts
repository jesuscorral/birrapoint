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

// quickstart.md scenario 6 / spec.md US6 (FR-020/FR-021): two judge browser sessions on the same
// table; fixing the order in one session must reorder + lock the other session within 1 s, with
// no manual reload/navigation. The scenario's second half — "sheets openable only in fixed
// sequence, only after order fixed and state InEvaluation" — is evaluation-sheet territory (US7,
// src/Birrapoint.Web/src/app/features/evaluation-sheet/), which doesn't exist on this branch yet. That part
// is deferred to the offline spec (src/Birrapoint.Web/e2e/us7-offline.spec.ts) once the sheet lands, not silently
// dropped.

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

const FIXTURE_PATH = path.resolve(__dirname, 'fixtures/tables-assignment.xlsx');

// Reused from the fixture's rows (src/Birrapoint.Web/e2e/fixtures/tables-assignment.xlsx, see
// us5-tables.spec.ts) purely to get two distinct-style beer entries into a table — this spec has
// no COI/BOS concern of its own, since the two judges provisioned below use fresh
// @birrapoint.local emails that don't match any fixture participant.
const NEUTRAL_ENTRY_NAME = 'Neutral Beer';
const NEUTRAL_PARTICIPANT_NAME = 'Neutral Participant';
const NEUTRAL_PARTICIPANT_EMAIL = 'neutral.participant@brew.example';
const BOS_ENTRY_NAME = 'BOS Beer';
const BOS_PARTICIPANT_NAME = 'Bos Participant';
const BOS_PARTICIPANT_EMAIL = 'bos.participant@brew.example';

function uniqueCompetitionName(): string {
  return `E2E Order Comp ${Date.now()}-${crypto.randomUUID()}`;
}

// SendInvitationHandler (BirraPoint.Organization Judges/Jobs) resets the invited judge's Keycloak password to a fresh
// one on every call, unconditionally -- including when the Keycloak account already exists (e.g.
// pre-provisioned by createJudgeUser below, purely to get the JUDGE realm role assigned; see the
// defect note near its call site). That makes the ProvisionedJudge.tempPassword captured at
// provisioning time stale the instant "Register judges" runs: the only reliable current password
// is the one actually delivered, so this reads it back out of the invitation email exactly as a
// real judge would have to.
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

// GET /me/tables hides Draft competitions (FR-020) and POST .../order requires Active/InEvaluation,
// so the organizer must advance the just-created competition out of Draft before the two judge
// sessions below can reach the table's order view. The real advance-state control ships on
// the organizer dashboard (FR-051) — this goes through it exactly as an organizer would: navigate
// to the dashboard, click the row's "Publicar" action, confirm the resulting alertdialog. Mirrors
// us13-dashboard.spec.ts's own advanceCompetitionState helper; kept separate (rather than a shared
// support module) since this one only ever performs the single Draft -> Active transition and
// locates the row by the competition id (via its still-Draft href) rather than by name, since this
// spec's own createCompetition doesn't return the generated name.
async function activateCompetition(page: Page, competitionId: string): Promise<void> {
  await page.goto('/organizer/dashboard');

  // Match by href *prefix*, not exact: OrganizerDashboardComponent.destination() routes Draft
  // competitions to /organizer/competitions/{id} but everything Active+ to
  // /organizer/competitions/{id}/tables, so an exact match would stop matching this same row the
  // moment the click below succeeds and the list refetches -- breaking the post-click badge
  // assertion.
  const row = page
    .locator('li.competition-list-row')
    .filter({ has: page.locator(`a[href^="/organizer/competitions/${competitionId}"]`) });
  await row.getByRole('button', { name: 'Publicar', exact: true }).click();

  const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
  await expect(dialog).toBeVisible();
  await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
  await expect(dialog).not.toBeVisible();

  const badge = row.locator('.badge');
  await expect(badge).toHaveText('Active');
}

test.describe('US6 — blind table dynamics: shared fixed order', () => {
  let judgeA: ProvisionedJudge;
  let judgeB: ProvisionedJudge;

  test.beforeAll(async () => {
    // Provisioned here purely to get the JUDGE realm role assigned (createJudgeUser does this via
    // the role-mappings endpoint, see support/keycloak-admin.ts). This exposes a real gap: the
    // app's own invitation path (Judges/Jobs/SendInvitationHandler ->
    // Common/Keycloak/KeycloakAdminClient.CreateUserAsync) never assigns any realm role to a newly
    // created Keycloak user, so a judge invited purely through the organizer's "Register judges"
    // UI -- with no Keycloak account pre-existing -- would get RequireRole("JUDGE") = 403 forever,
    // never able to complete login. us4-judges.spec.ts didn't catch this because it only asserts
    // the invitation email is delivered, it never logs the invited judge in. Reported upward
    // rather than patched here: it's Keycloak role-provisioning logic in an already-merged,
    // different story's slice, beyond a small targeted fix in this spec.
    const suffix = `${Date.now()}-${crypto.randomUUID()}`;
    judgeA = await createJudgeUser(`us6-judge-a-${suffix}@birrapoint.local`);
    judgeB = await createJudgeUser(`us6-judge-b-${suffix}@birrapoint.local`);
  });

  test.afterAll(async () => {
    // Guard against beforeAll having thrown partway through (e.g. Keycloak down) — an unguarded
    // `.id` here would mask the real failure with a TypeError in afterAll.
    if (judgeA?.id) {
      await deleteUser(judgeA.id);
    }
    if (judgeB?.id) {
      await deleteUser(judgeB.id);
    }
  });

  test('fixing the order in one judge session locks and reorders the other session on the same table within 1s', async ({
    page,
    browser,
  }) => {
    // Full organizer setup + two independent Keycloak-authenticated judge sessions comfortably
    // exceeds Playwright's 30s default.
    test.setTimeout(120_000);

    // --- Organizer: create competition, import 2 entries, consolidate, register both judges ---
    await goToLogin(page);
    await submitKeycloakLogin(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);
    await page.waitForURL('**/organizer/dashboard');

    const competitionId = await createCompetition(page, uniqueCompetitionName());

    // Beer import is wizard step 4; the fixture's rows all declare this category and use the
    // three styles below, so it has to exist and own them before any row can be Valid
    // (FR-052/FR-053).
    await defineCategory(page, competitionId, 'Estilos clásicos', ['21A', '20C', '1A']);
    await importEntries(page, competitionId, FIXTURE_PATH, 3);
    await expect(page.getByText('Importadas: 3.')).toBeVisible();

    // Neither of these two entries' owning participant matches either provisioned judge's email,
    // so no COI/BOS interaction is expected while assigning them below.
    const neutralBlindCode = await blindCodeForStyle(page, competitionId, '1A');
    const bosBlindCode = await blindCodeForStyle(page, competitionId, '20C');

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

    // Read back each judge's *current* temporary password from their delivered invitation (see
    // readTemporaryPasswordFromInvitation) rather than trusting judgeA/judgeB.tempPassword, which
    // is stale the instant "Register judges" above runs.
    const judgeATempPassword = await readTemporaryPasswordFromInvitation(
      page.request,
      judgeA.email,
    );
    const judgeBTempPassword = await readTemporaryPasswordFromInvitation(
      page.request,
      judgeB.email,
    );

    // --- Table setup: one table, both judges, both entries ---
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

    const judgeADisplayName = judgeA.email.slice(0, judgeA.email.indexOf('@'));
    const judgeBDisplayName = judgeB.email.slice(0, judgeB.email.indexOf('@'));

    await pointerDrag(page, judgeSeat(page, judgeADisplayName), mesa1Judges);
    await expect(judgeSeat(mesa1Judges, judgeADisplayName)).toBeVisible();

    await pointerDrag(page, judgeSeat(page, judgeBDisplayName), mesa1Judges);
    await expect(judgeSeat(mesa1Judges, judgeBDisplayName)).toBeVisible();

    // --- Draft -> Active, so /me/tables surfaces this table to both judges and POST .../order is
    // accepted (409 invalid-state-transition otherwise) ---
    await setRegistrationWindow(page, competitionId);
    await activateCompetition(page, competitionId);

    // --- Two independent judge sessions (separate browser contexts -> separate Keycloak SSO
    // sessions), each landing on the shared table's order view ---
    const contextA = await browser.newContext();
    const contextB = await browser.newContext();
    const pageA = await contextA.newPage();
    const pageB = await contextB.newPage();

    try {
      await loginAsJudge(pageA, judgeA.email, judgeATempPassword);
      await loginAsJudge(pageB, judgeB.email, judgeBTempPassword);

      const tableLinkA = pageA.getByRole('link', { name: new RegExp(`Mesa 1`) });
      await expect(tableLinkA).toContainText('Orden sin fijar');
      await tableLinkA.click();
      await pageA.waitForURL(`**/judge/tables/${mesa1Id}`);

      const tableLinkB = pageB.getByRole('link', { name: new RegExp(`Mesa 1`) });
      await expect(tableLinkB).toContainText('Orden sin fijar');
      await tableLinkB.click();
      await pageB.waitForURL(`**/judge/tables/${mesa1Id}`);

      const rowsA = pageA.locator('li.sample-row');
      await expect(rowsA).toHaveCount(2);
      const rowsB = pageB.locator('li.sample-row');
      await expect(rowsB).toHaveCount(2);

      // BR-01/FR-019: the blind sample view must never surface entrant data — structurally
      // asserted at the wire level by the backend contract test
      // (GetTableSamplesApiTests.GetTableSamplesPayloadNeverContainsEntrantFields); this is the UI-side
      // defensive check that none of it leaks into the rendered page either.
      for (const p of [pageA, pageB]) {
        const listText = await p.locator('ol.sample-order-list').innerText();
        for (const leaked of [
          NEUTRAL_ENTRY_NAME,
          NEUTRAL_PARTICIPANT_NAME,
          NEUTRAL_PARTICIPANT_EMAIL,
          BOS_ENTRY_NAME,
          BOS_PARTICIPANT_NAME,
          BOS_PARTICIPANT_EMAIL,
        ]) {
          expect(listText).not.toContain(leaked);
        }
      }

      const firstBlindCodeBefore = (
        await rowsA.nth(0).locator('.sample-blind-code').innerText()
      ).trim();
      const secondBlindCodeBefore = (
        await rowsA.nth(1).locator('.sample-blind-code').innerText()
      ).trim();

      // Exercise the keyboard-accessible reorder mechanism only (FR-020) — drag-and-drop reorder
      // mechanics are already covered in isolation by the Jest specs; this E2E's job is the
      // cross-session propagation, not re-proving the reorder gesture itself.
      await pageA.getByRole('button', { name: `Bajar ${firstBlindCodeBefore}` }).click();
      await expect(rowsA.nth(0).locator('.sample-blind-code')).toHaveText(secondBlindCodeBefore);
      await expect(rowsA.nth(1).locator('.sample-blind-code')).toHaveText(firstBlindCodeBefore);

      await pageA.getByRole('button', { name: 'Fijar orden' }).click();
      const confirmDialog = pageA.getByRole('alertdialog', { name: 'Confirmar fijar orden' });
      await expect(confirmDialog).toBeVisible();
      await confirmDialog.getByRole('button', { name: 'Confirmar fijar orden' }).click();

      // Judge A's own session reflects the fix immediately (local state update from the fixOrder
      // response, not dependent on the hub round-trip). Note: judgeADisplayName (the email
      // local-part, used above for the organizer's pre-login table assignment) no longer applies
      // here -- JudgeResolver backfills Judge.DisplayName from the Keycloak token's `name` claim
      // on first login (src/Modules/BirraPoint.Organization/Identity/JudgeResolver.cs), so once a judge has actually authenticated
      // their "fixed by" label is their real Keycloak name ("Test Judge" for both judges
      // provisioned by createJudgeUser, since it hardcodes that firstName/lastName). Rather than
      // pin that incidental test-data value, assert the format and then assert judge B's session
      // shows the identical label judge A's does -- the actual propagation invariant this
      // scenario is testing.
      const fixedStatusA = pageA.locator('p.order-status--fixed');
      await expect(fixedStatusA).toBeVisible();
      const fixedByLabel = (await fixedStatusA.innerText()).trim();
      expect(fixedByLabel).toMatch(/^Orden fijado por .+\.$/);
      await expect(pageA.locator('.drag-handle')).toHaveCount(0);
      await expect(pageA.getByRole('button', { name: /^(Subir|Bajar) / })).toHaveCount(0);
      await expect(pageA.getByRole('button', { name: 'Fijar orden' })).toHaveCount(0);

      // Judge B's session, with NO manual reload/navigation, reflects the fix via the live
      // TableOrderFixed hub event within the FR-021 ≤1s propagation budget — a bounded timeout
      // here (not a generous one) is what actually enforces that budget rather than just masking a
      // slower-than-spec regression.
      const fixedStatusB = pageB.locator('p.order-status--fixed');
      await expect(fixedStatusB).toBeVisible({ timeout: 1000 });
      await expect(fixedStatusB).toHaveText(fixedByLabel);
      await expect(pageB.locator('.drag-handle')).toHaveCount(0);
      await expect(pageB.getByRole('button', { name: /^(Subir|Bajar) / })).toHaveCount(0);
      await expect(pageB.getByRole('button', { name: 'Fijar orden' })).toHaveCount(0);

      // Judge B's sample order matches exactly what judge A fixed.
      await expect(rowsB.nth(0).locator('.sample-blind-code')).toHaveText(secondBlindCodeBefore);
      await expect(rowsB.nth(1).locator('.sample-blind-code')).toHaveText(firstBlindCodeBefore);
    } finally {
      await contextA.close();
      await contextB.close();
    }
  });
});

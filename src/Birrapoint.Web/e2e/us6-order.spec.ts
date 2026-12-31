import { test, expect, Page, Locator } from '@playwright/test';
import { createJudgeUser, deleteUser, ProvisionedJudge } from './support/keycloak-admin';
import { goToLogin, submitKeycloakLogin, loginAsJudge } from './support/auth';
import { beerName, registerBeersOfNewBrewer, SETUP_STYLES } from './support/brewers';
import { publishWithJudges } from './support/judges';
import { createCompetition, blindCodeForStyle, defineCategory } from './support/organizer-wizard';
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

const NEUTRAL_STYLE_CODE = '1A';
const BOS_STYLE_CODE = '20C';
const BREWER_NAME = 'Brewer Participant';

function uniqueCompetitionName(): string {
  return `E2E Order Comp ${Date.now()}-${crypto.randomUUID()}`;
}

function beerToken(scope: Page | Locator, blindCode: string): Locator {
  return scope.getByRole('button', { name: `Cerveza ${blindCode} — ver detalles`, exact: true });
}

function judgeSeat(scope: Page | Locator, displayName: string): Locator {
  return scope.getByRole('button', { name: `Juez ${displayName} — ver detalles`, exact: true });
}

function mesaCard(page: Page, name: string): Locator {
  return page
    .locator('article.mesa-card')
    .filter({ has: page.getByRole('heading', { level: 3, name, exact: true }) });
}

test.describe('US6 — blind table dynamics: shared fixed order', () => {
  let judgeA: ProvisionedJudge;
  let judgeB: ProvisionedJudge;

  test.beforeAll(async () => {
    const suffix = `${Date.now()}-${crypto.randomUUID()}`;
    judgeA = await createJudgeUser(`us6-judge-a-${suffix}@birrapoint.local`, 'Judge A');
    judgeB = await createJudgeUser(`us6-judge-b-${suffix}@birrapoint.local`, 'Judge B');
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

    // --- Organizer: a published competition with both judges accepted and two beers registered ---
    await goToLogin(page);
    await submitKeycloakLogin(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);
    await page.waitForURL('**/organizer/dashboard');

    const competitionId = await createCompetition(page, uniqueCompetitionName());

    await defineCategory(page, competitionId, 'Estilos clásicos', SETUP_STYLES);

    // Draft -> Active, so /me/tables surfaces the table to both judges and POST .../order is
    // accepted (409 invalid-state-transition otherwise).
    await publishWithJudges(page, browser, competitionId, [judgeA, judgeB]);

    // The brewer does not judge, so no COI/BOS interaction is expected while assigning the beers.
    const brewerEmail = await registerBeersOfNewBrewer(
      page,
      browser,
      competitionId,
      [{ style: NEUTRAL_STYLE_CODE }, { style: BOS_STYLE_CODE }],
      BREWER_NAME,
    );
    const neutralBlindCode = await blindCodeForStyle(page, competitionId, NEUTRAL_STYLE_CODE);
    const bosBlindCode = await blindCodeForStyle(page, competitionId, BOS_STYLE_CODE);

    // --- Table setup: one table, both judges, both entries ---
    await page.goto(`/organizer/competitions/${competitionId}/tables`);
    await expect(page.getByRole('heading', { name: 'Gestión de mesas' })).toBeVisible();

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

    await pointerDrag(page, judgeSeat(page, judgeA.name), mesa1Judges);
    await expect(judgeSeat(mesa1Judges, judgeA.name)).toBeVisible();

    await pointerDrag(page, judgeSeat(page, judgeB.name), mesa1Judges);
    await expect(judgeSeat(mesa1Judges, judgeB.name)).toBeVisible();

    // --- Two independent judge sessions (separate browser contexts -> separate Keycloak SSO
    // sessions), each landing on the shared table's order view ---
    const contextA = await browser.newContext();
    const contextB = await browser.newContext();
    const pageA = await contextA.newPage();
    const pageB = await contextB.newPage();

    try {
      await loginAsJudge(pageA, judgeA.email, judgeA.password);
      await loginAsJudge(pageB, judgeB.email, judgeB.password);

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
          beerName(NEUTRAL_STYLE_CODE),
          beerName(BOS_STYLE_CODE),
          BREWER_NAME,
          brewerEmail,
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
      // response, not dependent on the hub round-trip). Judge B's session must then show the
      // identical label, which is the propagation this scenario is testing.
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

import { test, expect, Page, Locator } from '@playwright/test';
import { goToLogin, submitKeycloakLogin } from './support/auth';
import {
  brewersLink,
  openBeersStep,
  registerBeers,
  registerBeersOfNewBrewer,
  SETUP_STYLES,
} from './support/brewers';
import { publishWithJudges } from './support/judges';
import { createJudgeUser, deleteUser, ProvisionedJudge } from './support/keycloak-admin';
import { createCompetition, blindCodeForStyle, defineCategory } from './support/organizer-wizard';
import { addTable, dropBeerOnTable, pointerDrag } from './support/board';

// quickstart.md scenario 5 / spec.md US5 (FR-016/FR-017/FR-018), extended with:
// assigning a judge onto a table alongside a beer they own -> 409 conflict-of-interest, nothing
// persisted; assigning a judge who owns a *different*, still-unassigned entry -> succeeds and
// flags that entry Not Valid for BOS; click-to-detail (beer + judge, including on already-assigned
// items and immediately after a completed drag) and real pointer-simulated drag-and-drop between
// "Unassigned" and MesaCards and between two MesaCards.

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

// Two judges who also take part with a beer.
const COI_PARTICIPANT_EMAIL = `us5-coi-${crypto.randomUUID()}@birrapoint.local`;
const BOS_PARTICIPANT_EMAIL = `us5-bos-${crypto.randomUUID()}@birrapoint.local`;
const COI_JUDGE_DISPLAY_NAME = 'Test Coi';
const BOS_JUDGE_DISPLAY_NAME = 'Test Bos';

function uniqueCompetitionName(): string {
  return `E2E Tables Comp ${Date.now()}-${crypto.randomUUID()}`;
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

async function prepareTables(page: Page, judges: ProvisionedJudge[]) {
  const competitionId = await createCompetition(page, uniqueCompetitionName());

  const browser = page.context().browser()!;
  await defineCategory(page, competitionId, 'Estilos clásicos', SETUP_STYLES);
  await publishWithJudges(page, browser, competitionId, judges);

  // --- Each judge registers a beer of their own, and a brewer who does not judge a third one ---
  await openBeersStep(page, competitionId);
  const url = (await brewersLink(page).innerText()).trim();
  const [coiJudge, bosJudge] = judges;
  await registerBeers(browser, url, coiJudge, [{ style: '21A' }]);
  await registerBeers(browser, url, bosJudge, [{ style: '20C' }]);
  await registerBeersOfNewBrewer(page, browser, competitionId, [{ style: '1A' }]);

  const coiBeerBlindCode = await blindCodeForStyle(page, competitionId, '21A');
  const bosBeerBlindCode = await blindCodeForStyle(page, competitionId, '20C');
  const neutralBeerBlindCode = await blindCodeForStyle(page, competitionId, '1A');

  // --- Table management ---
  await page.goto(`/organizer/competitions/${competitionId}/tables`);
  await expect(page.getByRole('heading', { name: 'Gestión de mesas' })).toBeVisible();

  await addTable(page, 'Mesa 1');
  await expect(mesaCard(page, 'Mesa 1')).toBeVisible();

  await addTable(page, 'Mesa 2');
  await expect(mesaCard(page, 'Mesa 2')).toBeVisible();

  const mesa1 = mesaCard(page, 'Mesa 1');
  const mesa2 = mesaCard(page, 'Mesa 2');
  const mesa1Id = await mesa1.getAttribute('data-table-id');
  const mesa2Id = await mesa2.getAttribute('data-table-id');
  if (!mesa1Id || !mesa2Id) {
    throw new Error('Table id missing from data-table-id attribute.');
  }

  const unassignedBeers = page.locator('#beers-unassigned');
  const unassignedJudges = page.locator('#judges-unassigned');
  const mesa1Beers = page.locator(`#beers-${mesa1Id}`);
  const mesa1Judges = page.locator(`#judges-${mesa1Id}`);
  const mesa2Beers = page.locator(`#beers-${mesa2Id}`);
  const mesa2Judges = page.locator(`#judges-${mesa2Id}`);

  return {
    coiBeerBlindCode,
    bosBeerBlindCode,
    neutralBeerBlindCode,
    unassignedBeers,
    unassignedJudges,
    mesa1Beers,
    mesa1Judges,
    mesa2Beers,
    mesa2Judges,
  };
}

test.describe('US5 — table management: COI protection, BOS flagging, detail modals, drag-and-drop', () => {
  test.describe.configure({ mode: 'serial' });

  const judges: ProvisionedJudge[] = [];

  test.beforeAll(async () => {
    judges.push(await createJudgeUser(COI_PARTICIPANT_EMAIL, 'Coi'));
    judges.push(await createJudgeUser(BOS_PARTICIPANT_EMAIL, 'Bos'));
  });

  test.afterAll(async () => {
    for (const judge of judges.splice(0)) {
      await deleteUser(judge.id);
    }
  });

  test.beforeEach(async ({ page }) => {
    await goToLogin(page);
    await submitKeycloakLogin(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);
    await page.waitForURL('**/organizer/dashboard');
  });

  test(
    'rejects a COI assignment and supports detail modals plus drag-and-drop',
    { tag: '@smoke' },
    async ({ page }) => {
      // Organizer setup (category, beers, judges, tables) plus the drag-and-drop checks exceed the
      // 30 s default.
      test.setTimeout(120_000);

      const {
        coiBeerBlindCode,
        unassignedBeers,
        unassignedJudges,
        neutralBeerBlindCode,
        mesa1Beers,
        mesa1Judges,
        mesa2Beers,
        mesa2Judges,
      } = await prepareTables(page, judges);

      // 1) Drag the COI beer from Unassigned onto Mesa 1.
      await dropBeerOnTable(page, coiBeerBlindCode, mesa1Beers);
      await expect(beerToken(mesa1Beers, coiBeerBlindCode)).toBeVisible();
      await expect(beerToken(unassignedBeers, coiBeerBlindCode)).toHaveCount(0);

      // 2) Drag the COI judge (owns the beer just seated at Mesa 1) onto Mesa 1 -> 409, atomic
      //    rollback: nothing persisted.
      await pointerDrag(page, judgeSeat(page, COI_JUDGE_DISPLAY_NAME), mesa1Judges);

      const conflictDialog = page.getByRole('alertdialog', { name: 'Conflicto de interés' });
      await expect(conflictDialog).toBeVisible();
      await expect(
        conflictDialog.getByText(
          `${COI_JUDGE_DISPLAY_NAME} tiene un conflicto con: ${coiBeerBlindCode}`,
        ),
      ).toBeVisible();
      await conflictDialog.getByRole('button', { name: 'Cerrar' }).click();
      await expect(conflictDialog).toBeHidden();

      // Rejected -> still Unassigned, never seated at Mesa 1.
      await expect(judgeSeat(unassignedJudges, COI_JUDGE_DISPLAY_NAME)).toBeVisible();
      await expect(judgeSeat(mesa1Judges, COI_JUDGE_DISPLAY_NAME)).toHaveCount(0);

      // 3) Drag the BOS judge (owns a *different*, still-unassigned entry -- no direct collision
      //    with what's on Mesa 2) onto Mesa 2 -> succeeds and flags their own entry elsewhere.
      await pointerDrag(page, judgeSeat(page, BOS_JUDGE_DISPLAY_NAME), mesa2Judges);
      await expect(judgeSeat(mesa2Judges, BOS_JUDGE_DISPLAY_NAME)).toBeVisible();

      const bosBanner = page.getByRole('status');
      await expect(bosBanner).toContainText(
        '1 cerveza deja de ser válida para Best of Show (BOS).',
      );

      await bosBanner.getByRole('button', { name: 'Descartar' }).click();
      await expect(bosBanner).toBeHidden();

      // 4) Click (no drag) the now-seated BOS judge -> opens the judge detail modal.
      await judgeSeat(page, BOS_JUDGE_DISPLAY_NAME).click();
      let modal = page.getByRole('dialog', { name: 'Detalles del juez' });
      await expect(modal).toBeVisible();
      await expect(modal.getByText(BOS_JUDGE_DISPLAY_NAME, { exact: true })).toBeVisible();
      await expect(modal.getByText(BOS_PARTICIPANT_EMAIL, { exact: true })).toBeVisible();
      await expect(modal.getByText('Mesa asignada: Mesa 2')).toBeVisible();
      await modal.getByRole('button', { name: 'Cerrar' }).click();
      await expect(modal).toBeHidden();

      // 5) Click (no drag) the now-seated COI beer -> opens the beer detail modal; close via Escape.
      await beerToken(page, coiBeerBlindCode).click();
      modal = page.getByRole('dialog', { name: 'Detalles de la cerveza' });
      await expect(modal).toBeVisible();
      await expect(modal.getByText(coiBeerBlindCode, { exact: true })).toBeVisible();
      await expect(modal.getByText('Mesa asignada: Mesa 1')).toBeVisible();
      await page.keyboard.press('Escape');
      await expect(modal).toBeHidden();

      // 6) Drag the neutral beer from Unassigned onto Mesa 1.
      await dropBeerOnTable(page, neutralBeerBlindCode, mesa1Beers);
      await expect(beerToken(mesa1Beers, neutralBeerBlindCode)).toBeVisible();
      await expect(beerToken(unassignedBeers, neutralBeerBlindCode)).toHaveCount(0);

      // 7) Immediately after that drop, a plain click on it still opens the detail modal instead of
      //    starting/re-arming a drag.
      await beerToken(page, neutralBeerBlindCode).click();
      modal = page.getByRole('dialog', { name: 'Detalles de la cerveza' });
      await expect(modal).toBeVisible();
      await modal.getByRole('button', { name: 'Cerrar' }).click();
      await expect(modal).toBeHidden();

      // 8) Drag the neutral beer again, this time between two MesaCards (Mesa 1 -> Mesa 2).
      await dropBeerOnTable(page, neutralBeerBlindCode, mesa2Beers, mesa1Beers);
      await expect(beerToken(mesa2Beers, neutralBeerBlindCode)).toBeVisible();
      await expect(beerToken(mesa1Beers, neutralBeerBlindCode)).toHaveCount(0);
    },
  );

  // The flag follows being a judge of the competition, not the seat (FR-226), so the board shows it
  // without a reload.
  test('marks a judge-owned unassigned entry as Not Valid for BOS once the judge is seated', async ({
    page,
  }) => {
    test.setTimeout(120_000);
    const { bosBeerBlindCode, unassignedBeers, mesa2Judges } = await prepareTables(page, judges);

    await pointerDrag(page, judgeSeat(page, BOS_JUDGE_DISPLAY_NAME), mesa2Judges);
    await expect(judgeSeat(mesa2Judges, BOS_JUDGE_DISPLAY_NAME)).toBeVisible();

    const bosBanner = page.getByRole('status');
    await expect(bosBanner).toContainText('1 cerveza deja de ser válida para Best of Show (BOS).');

    await expect(beerToken(unassignedBeers, bosBeerBlindCode)).toHaveClass(
      /beer-token--bos-flagged/,
    );
  });
});

import path from 'node:path';
import { test, expect, Page, Locator } from '@playwright/test';
import { createJudgeUser, deleteUser, ProvisionedJudge } from './support/keycloak-admin';
import { loginAsJudge, loginAsOrganizer } from './support/auth';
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

// US45 / SC-065: the last submission of another judge enables "Cerrar mesa" on a
// judge's open table page in 1 s or less, without a reload.

const FIXTURE_PATH = path.resolve(__dirname, 'fixtures/tables-assignment.xlsx');
// A style whose participant matches neither judge, so no conflict of interest applies.
const NEUTRAL_STYLE_CODE = '1A';
const SECTIONS = ['Aroma', 'Apariencia', 'Sabor', 'Sensación en boca', 'Impresión general'];
// Totals 20 and 23: within 7 points, so no discrepancy keeps the table blocked.
const JUDGE_A_SCORES = [4, 2, 8, 2, 4];
const JUDGE_B_SCORES = [5, 2, 9, 3, 4];

function judgeSeat(scope: Page | Locator, email: string): Locator {
  const displayName = email.slice(0, email.indexOf('@'));
  return scope.getByRole('button', { name: `Judge ${displayName} — view details`, exact: true });
}

async function advanceCompetitionState(
  page: Page,
  competitionName: string,
  actionLabel: string,
  expectedState: string,
): Promise<void> {
  const row = page.locator('li.competition-list-row').filter({ hasText: competitionName });
  await row.getByRole('button', { name: actionLabel, exact: true }).click();
  const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
  await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
  await expect(dialog).not.toBeVisible();
  await expect(row.locator('.badge')).toHaveText(expectedState);
}

async function readTemporaryPassword(request: Page['request'], email: string): Promise<string> {
  const message = await waitForMailpitMessageTo(request, email);
  const detail = await fetchMailpitMessageDetail(request, message.ID);
  const match = /Your temporary password is: \*([^*]+)\*/.exec(detail.Text);
  if (!match) {
    throw new Error(`Could not find a temporary password in the invitation email to ${email}.`);
  }
  return match[1];
}

async function openOnlySample(page: Page, blindCode: string, scores: number[]): Promise<void> {
  await page.locator('a.evaluate-action').click();
  await expect(page.locator('h1')).toHaveText(blindCode);
  for (const [index, legend] of SECTIONS.entries()) {
    await page.getByRole('button', { name: legend }).click();
    const fieldset = page
      .locator('fieldset.evaluation-section')
      .filter({ has: page.locator('legend', { hasText: legend }) });
    await fieldset.getByLabel('Puntuación').fill(String(scores[index]));
    await fieldset
      .getByLabel('Comentario')
      .fill(`${legend}: note long enough to satisfy the minimum comment length.`);
  }
  await page.getByRole('button', { name: 'Resumen' }).click();
}

function isSubmission(response: { url(): string; request(): { method(): string } }): boolean {
  return (
    response.request().method() === 'POST' &&
    /\/api\/v1\/me\/tables\/.+\/evaluations$/.test(new URL(response.url()).pathname)
  );
}

// Tells whether the server has confirmed the latest `JoinTable` of this page's hub connection, read
// from the SignalR JSON frames (records end with U+001E). Without it the test could measure the hub
// still starting instead of the propagation of the event.
function watchTableJoin(page: Page): { joined: () => boolean; reset: () => void } {
  let joined = false;
  const records = (payload: string | Buffer) =>
    String(payload)
      .split('\u001e')
      .filter((record) => record.length > 0)
      .map(
        (record) =>
          JSON.parse(record) as {
            type?: number;
            target?: string;
            invocationId?: string;
            error?: string;
          },
      );

  page.on('websocket', (socket) => {
    let joinInvocationId: string | undefined;
    socket.on('framesent', ({ payload }) => {
      for (const message of records(payload)) {
        if (message.target === 'JoinTable') {
          joinInvocationId = message.invocationId;
        }
      }
    });
    socket.on('framereceived', ({ payload }) => {
      for (const message of records(payload)) {
        if (message.type === 3 && message.invocationId === joinInvocationId && !message.error) {
          joined = true;
        }
      }
    });
  });

  return { joined: () => joined, reset: () => (joined = false) };
}

test.describe('US45 — close-table readiness', () => {
  let judgeA: ProvisionedJudge;
  let judgeB: ProvisionedJudge;

  test.beforeAll(async () => {
    const suffix = `${Date.now()}-${crypto.randomUUID()}`;
    judgeA = await createJudgeUser(`us45-judge-a-${suffix}@birrapoint.local`);
    judgeB = await createJudgeUser(`us45-judge-b-${suffix}@birrapoint.local`);
  });

  test.afterAll(async () => {
    if (judgeA?.id) {
      await deleteUser(judgeA.id);
    }
    if (judgeB?.id) {
      await deleteUser(judgeB.id);
    }
  });

  test("another judge's last submission enables the close button without a reload", async ({
    page,
    browser,
  }) => {
    test.setTimeout(150_000);

    await loginAsOrganizer(page);
    const competitionName = `E2E Readiness Comp ${Date.now()}-${crypto.randomUUID()}`;
    const competitionId = await createCompetition(page, competitionName);
    await defineCategory(page, competitionId, 'Estilos clásicos', ['21A', '20C', '1A']);
    await importEntries(page, competitionId, FIXTURE_PATH, 3);
    await expect(page.getByText('Importadas: 3.')).toBeVisible();
    const blindCode = await blindCodeForStyle(page, competitionId, NEUTRAL_STYLE_CODE);

    await page.goto(`/organizer/competitions/${competitionId}/judges`);
    await page
      .getByLabel('Judge emails (one per line, or comma-separated)')
      .fill([judgeA.email, judgeB.email].join('\n'));
    await page.getByRole('button', { name: 'Register judges' }).click();
    const report = page.locator('div[aria-label="Registration report"]');
    await expect(report.getByText(judgeA.email, { exact: true })).toBeVisible();
    await expect(report.getByText(judgeB.email, { exact: true })).toBeVisible();
    await notifyJudges(page);
    const passwordA = await readTemporaryPassword(page.request, judgeA.email);
    const passwordB = await readTemporaryPassword(page.request, judgeB.email);

    await page.goto(`/organizer/competitions/${competitionId}/tables`);
    await addTable(page, 'Mesa 1');
    const mesa = page
      .locator('article.mesa-card')
      .filter({ has: page.getByRole('heading', { level: 3, name: 'Mesa 1', exact: true }) });
    await expect(mesa).toBeVisible();
    const tableId = await mesa.getAttribute('data-table-id');
    if (!tableId) {
      throw new Error('Table id missing from data-table-id attribute.');
    }
    await dropBeerOnTable(page, blindCode, page.locator(`#beers-${tableId}`));
    const judges = page.locator(`#judges-${tableId}`);
    for (const judge of [judgeA, judgeB]) {
      await pointerDrag(page, judgeSeat(page, judge.email), judges);
      await expect(judgeSeat(judges, judge.email)).toBeVisible();
    }

    await setRegistrationWindow(page, competitionId);
    await page.goto('/organizer/dashboard');
    await advanceCompetitionState(page, competitionName, 'Publicar', 'Active');
    await advanceCompetitionState(page, competitionName, 'Start evaluation', 'InEvaluation');

    const contextA = await browser.newContext();
    const contextB = await browser.newContext();
    const pageA = await contextA.newPage();
    const pageB = await contextB.newPage();
    const hubA = watchTableJoin(pageA);

    try {
      // --- Judge A fixes the order and submits ---
      await loginAsJudge(pageA, judgeA.email, passwordA);
      await pageA.getByRole('link', { name: /Mesa 1/ }).click();
      await pageA.getByRole('button', { name: 'Fijar orden' }).click();
      await pageA
        .getByRole('alertdialog', { name: 'Confirmar fijar orden' })
        .getByRole('button', { name: 'Confirmar fijar orden' })
        .click();
      await expect(pageA.locator('p.order-status--fixed')).toBeVisible();

      await openOnlySample(pageA, blindCode, JUDGE_A_SCORES);
      const [submitA] = await Promise.all([
        pageA.waitForResponse(isSubmission),
        pageA.getByRole('button', { name: 'Enviar evaluación' }).click(),
      ]);
      expect(submitA.status()).toBe(201);
      await pageA.waitForURL(`**/judge/tables/${tableId}`);

      // --- Judge B gets as far as the submit button ---
      await loginAsJudge(pageB, judgeB.email, passwordB);
      await pageB.getByRole('link', { name: /Mesa 1/ }).click();
      await openOnlySample(pageB, blindCode, JUDGE_B_SCORES);

      // --- Judge A's table page, with its hub group joined: disabled, and it says why ---
      hubA.reset();
      await pageA.reload();
      await expect.poll(hubA.joined).toBe(true);

      const closeButtonA = pageA.getByRole('button', { name: 'Cerrar mesa' });
      // toBeDisabled() honours aria-disabled, so toBeEnabled() below really observes the change.
      await expect(closeButtonA).toBeDisabled();
      await closeButtonA.focus();
      await pageA.keyboard.press('Enter');
      const reasonsA = pageA.locator('div.close-table [role="alert"]');
      await expect(reasonsA).toContainText('faltan evaluaciones');
      await expect(reasonsA).toContainText(blindCode);

      // --- Judge B submits; from the `201`, judge A's page has 1 s (SC-065) ---
      const submitResponseB = pageB.waitForResponse(isSubmission);
      const submitClickB = pageB.getByRole('button', { name: 'Enviar evaluación' }).click();
      const submitB = await submitResponseB;
      await expect(closeButtonA).toBeEnabled({ timeout: 1000 });
      await expect(reasonsA).toHaveCount(0);
      expect(submitB.status()).toBe(201);
      expect(((await submitB.json()) as { status: string }).status).toBe('Confirmed');
      await submitClickB;
    } finally {
      await contextA.close();
      await contextB.close();
    }
  });
});

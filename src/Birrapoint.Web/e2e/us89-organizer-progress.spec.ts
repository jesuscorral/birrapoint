import AxeBuilder from '@axe-core/playwright';
import { test, expect } from '@playwright/test';
import type { APIResponse, Page } from '@playwright/test';
import { captureBearerToken } from './support/api';
import { loginAsJudge, loginAsOrganizer } from './support/auth';
import { addTable, dropBeerOnTable, pointerDrag } from './support/board';
import { beerName, registerBeersOfNewBrewer, SETUP_STYLES } from './support/brewers';
import { API_BASE_URL } from './support/env';
import { publishWithJudges } from './support/judges';
import { createJudgeUser, deleteUser } from './support/keycloak-admin';
import type { ProvisionedJudge } from './support/keycloak-admin';
import {
  blindCodesByStyle,
  createCompetition,
  defineCategory,
  judgeSeat,
} from './support/organizer-wizard';

// quickstart.md scenarios 89 to 91 (US89, US90, US91): the organizer follows two judges from the
// progress of the competition to a table and to what one of them wrote, always without reloading.
// The judges send their sheets through the API: their screens have their own specs.

// FR-387, the same limit as the other live screens.
const LIVE = { timeout: 1000 };
const COMMENT = 'Una nota lo bastante larga para el mínimo.';

async function expectNoA11yViolations(page: Page, label: string): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, `${label}: ${JSON.stringify(results.violations, null, 2)}`).toEqual(
    [],
  );
}

/** A judge signed in for real, who works through the API. */
class RemoteJudge {
  private constructor(
    private readonly page: Page,
    private readonly tableId: string,
    private readonly authorization: string,
  ) {}

  static async signIn(page: Page, judge: ProvisionedJudge, tableId: string): Promise<RemoteJudge> {
    await loginAsJudge(page, judge.email, judge.password);
    return new RemoteJudge(page, tableId, await captureBearerToken(page, () => page.reload()));
  }

  async fixOrder(orderedBeerEntryIds: string[]): Promise<void> {
    const response = await this.post('order', { orderedBeerEntryIds });
    expect(response.ok(), await response.text()).toBe(true);
  }

  async submit(beerEntryId: string, flavor: number, extra: object = {}): Promise<void> {
    const response = await this.post('evaluations', {
      beerEntryId,
      scores: { aroma: 6, appearance: 2, flavor, mouthfeel: 3, overall: 5 },
      comments: {
        aroma: COMMENT,
        appearance: COMMENT,
        flavor: COMMENT,
        mouthfeel: COMMENT,
        overall: COMMENT,
      },
      ...extra,
    });
    expect(response.status(), await response.text()).toBe(201);
  }

  private post(path: string, data: object): Promise<APIResponse> {
    return this.page.request.post(`${API_BASE_URL}/api/v1/me/tables/${this.tableId}/${path}`, {
      headers: {
        Authorization: this.authorization,
        'X-Idempotency-Key': crypto.randomUUID(),
      },
      data,
    });
  }
}

test.describe('US89-US91: the organizer follows the judging', () => {
  let ana: ProvisionedJudge;
  let berta: ProvisionedJudge;

  test.beforeAll(async () => {
    const suffix = crypto.randomUUID();
    ana = await createJudgeUser(`us89-ana-${suffix}@birrapoint.local`, 'Ana');
    berta = await createJudgeUser(`us89-berta-${suffix}@birrapoint.local`, 'Berta');
  });

  test.afterAll(async () => {
    for (const judge of [ana, berta]) {
      if (judge?.id) {
        await deleteUser(judge.id);
      }
    }
  });

  test('goes from the competition to a table and to a judge, and everything changes by itself', async ({
    page,
    browser,
  }) => {
    test.setTimeout(180_000);

    await loginAsOrganizer(page);
    const name = `E2E Progress ${crypto.randomUUID()}`;
    const competitionId = await createCompetition(page, name);
    await defineCategory(page, competitionId, 'Estilos clásicos', SETUP_STYLES);
    await publishWithJudges(page, browser, competitionId, [ana, berta]);
    await registerBeersOfNewBrewer(page, browser, competitionId);
    const byStyle = await blindCodesByStyle(page, competitionId);
    const styles = SETUP_STYLES.slice(0, 2);

    await page.goto(`/organizer/competitions/${competitionId}/tables`);
    await addTable(page, 'Mesa 1');
    const card = page
      .locator('article.mesa-card')
      .filter({ has: page.getByRole('heading', { level: 3, name: 'Mesa 1', exact: true }) });
    await expect(card).toHaveAttribute('data-table-id', /.+/);
    const tableId = (await card.getAttribute('data-table-id'))!;
    for (const style of styles) {
      await dropBeerOnTable(page, byStyle.get(style)![0]!, page.locator(`#beers-${tableId}`));
    }
    const seats = page.locator(`#judges-${tableId}`);
    for (const judge of [ana, berta]) {
      await pointerDrag(page, judgeSeat(page, judge.name), seats);
      await expect(judgeSeat(seats, judge.name)).toBeVisible();
    }

    await page.goto('/organizer/dashboard');
    const competition = page.locator('li.competition-list-row').filter({ hasText: name });
    await competition.getByRole('button', { name: 'Iniciar evaluación', exact: true }).click();
    await page
      .getByRole('alertdialog', { name: 'Confirmar cambio de estado' })
      .getByRole('button', { name: 'Confirmar', exact: true })
      .click();
    await expect(competition.locator('.badge')).toHaveText('En evaluación');

    const contexts = await Promise.all([browser.newContext(), browser.newContext()]);
    try {
      const [judgeA, judgeB] = await Promise.all([
        RemoteJudge.signIn(await contexts[0].newPage(), ana, tableId),
        RemoteJudge.signIn(await contexts[1].newPage(), berta, tableId),
      ]);

      // --- US89: each table and each beer, by blind code and style only ---
      await competition.locator('a.competition-list-item').click();
      const table = page.locator(`li.table-progress-row[data-table-id="${tableId}"]`);
      const beers = table.locator('.sample-list li');
      await expect(beers).toHaveCount(2);
      await expect(beers.nth(0)).toContainText('0 de 2');
      for (const style of styles) {
        await expect(page.getByText(beerName(style))).toHaveCount(0);
      }
      const ids = await beers
        .locator('button')
        .evaluateAll((buttons) => buttons.map((button) => button.getAttribute('data-entry-id')!));
      const codes = await beers.locator('button').allInnerTexts();

      await judgeA.fixOrder(ids);
      await judgeA.submit(ids[0]!, 4, {
        descriptors: { offFlavors: ['Smoky'] },
        feedback: 'La volvería a pedir.',
      });
      await expect(beers.nth(0)).toContainText('1 de 2', LIVE);
      await expect(table.locator('.table-progress-count')).toHaveText('1 / 4 (25%)');
      await expectNoA11yViolations(page, 'progress');

      // --- US90: the table, by judge and by beer ---
      await table.getByRole('link', { name: 'Ver por juez y cerveza: Mesa 1' }).click();
      await expect(page.getByRole('heading', { level: 1, name: 'Mesa 1' })).toBeVisible();
      const byJudge = page.locator('table[data-group="judges"] tbody tr');
      const anaRow = byJudge.filter({ hasText: ana.name });
      const bertaRow = byJudge.filter({ hasText: berta.name });
      await expect(anaRow.locator('td')).toHaveText(['1 de 2', 'Enviada (20)', 'Pendiente']);
      await expect(bertaRow.locator('td')).toHaveText(['0 de 2', 'Pendiente', 'Pendiente']);

      await judgeB.submit(ids[0]!, 18);
      const discrepancies = page.locator('.discrepancies');
      await expect(discrepancies).toContainText(codes[0]!, LIVE);
      await expect(discrepancies).toContainText(`${ana.name} 20`);
      await expect(discrepancies).toContainText(`${berta.name} 34`);
      await expect(bertaRow.locator('td')).toHaveText([
        '1 de 2',
        'Pendiente de consenso (34)',
        'Pendiente',
      ]);
      await expect(
        page.locator('table[data-group="samples"] tbody tr').filter({ hasText: codes[0]! }),
      ).toContainText('2 de 2');
      await expectNoA11yViolations(page, 'table');

      // --- US91: what one judge wrote ---
      await anaRow.getByRole('link', { name: ana.name }).click();
      await expect(page.getByRole('heading', { level: 1, name: ana.name })).toBeVisible();
      const sheets = page.locator('article');
      await expect(sheets.nth(0)).toContainText(`6 — ${COMMENT}`);
      await expect(sheets.nth(0)).toContainText('Total: 20');
      await expect(sheets.nth(0)).toContainText('Ahumado');
      await expect(sheets.nth(0)).toContainText('La volvería a pedir.');
      await expect(sheets.nth(1)).toContainText('Pendiente');
      await expect(page.locator('main').locator('button, input, textarea, select')).toHaveCount(0);
      await expectNoA11yViolations(page, 'judge');

      await judgeA.submit(ids[1]!, 10);
      await expect(sheets.nth(1)).toContainText('Total: 26', LIVE);

      // --- A removed judge no longer counts, and what they wrote can still be read (FR-388) ---
      await page.getByRole('link', { name: 'Mesa 1' }).click();
      await page.getByRole('link', { name: 'Seguimiento' }).click();
      await expect(table.locator('.table-progress-count')).toHaveText('3 / 4 (75%)');
      await table.getByRole('button', { name: `Eliminar a ${berta.name} de Mesa 1` }).click();
      await page
        .getByRole('alertdialog', { name: 'Confirmar eliminar juez' })
        .getByRole('button', { name: 'Confirmar eliminar juez' })
        .click();
      await expect(table.locator('.table-progress-count')).toHaveText('2 / 2 (100%)');
      await expect(table).not.toContainText('Discrepancia abierta');

      await table.getByRole('link', { name: 'Ver por juez y cerveza: Mesa 1' }).click();
      await expect(bertaRow).toContainText('Retirado');
      await expect(bertaRow).toContainText('(34)');
      await expect(page.locator('.discrepancies')).toHaveCount(0);
    } finally {
      await Promise.all(contexts.map((context) => context.close()));
    }
  });
});

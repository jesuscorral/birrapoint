import AxeBuilder from '@axe-core/playwright';
import { test, expect } from '@playwright/test';
import type { Locator, Page } from '@playwright/test';
import { loginAsJudge, loginAsOrganizer } from './support/auth';
import { addTable, dropBeerOnTable, pointerDrag } from './support/board';
import { registerBeersOfNewBrewer, SETUP_STYLES } from './support/brewers';
import { publishWithJudges } from './support/judges';
import { createJudgeUser, deleteUser } from './support/keycloak-admin';
import type { ProvisionedJudge } from './support/keycloak-admin';
import { waitForDraftWithComments } from './support/offline';
import {
  blindCodesByStyle,
  createCompetition,
  defineCategory,
  judgeSeat,
} from './support/organizer-wizard';

// quickstart.md scenarios 84 and 85 (US84, US85), on a phone: the judge orders the samples and
// scores one with the bars.

const PHONE = { width: 360, height: 740 };
const MINIMUM_TARGET = 44;
const COMMENT = 'Note long enough to satisfy the minimum comment length.';

async function expectNoA11yViolations(page: Page, label: string): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, `${label}: ${JSON.stringify(results.violations, null, 2)}`).toEqual(
    [],
  );
}

/** Nothing is cut off sideways and every control of the page's content can be hit by a finger. */
async function expectFitsPhone(page: Page): Promise<void> {
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
  );
  expect(overflow, 'no sideways scroll').toBeLessThanOrEqual(0);

  const controls = page.locator('main').locator('button, a, input[type="range"], .drag-handle');
  for (const control of await controls.all()) {
    const box = (await control.boundingBox())!;
    const name = `${await control.innerText()} ${await control.getAttribute('aria-label')}`;
    expect(box.height, `height of ${name}`).toBeGreaterThanOrEqual(MINIMUM_TARGET);
    expect(box.width, `width of ${name}`).toBeGreaterThanOrEqual(MINIMUM_TARGET);
  }
}

async function openSection(page: Page, name: string): Promise<{ section: Locator; bar: Locator }> {
  await page.getByRole('button', { name }).tap();
  // The legend also tells the range: "Aroma (0–12)".
  const section = page.getByRole('group', { name: new RegExp(`^${name} \\(`) });
  return { section, bar: section.getByRole('slider', { name: 'Puntuación' }) };
}

async function tapBar(bar: Locator, end: 'start' | 'end'): Promise<void> {
  const { width, height } = (await bar.boundingBox())!;
  await bar.tap({ position: { x: end === 'start' ? 6 : width - 6, y: height / 2 } });
}

test.describe('US84, US85: the judge screens on a phone', () => {
  let judge: ProvisionedJudge;

  test.beforeAll(async () => {
    judge = await createJudgeUser(`us84-judge-${crypto.randomUUID()}@birrapoint.local`);
  });

  test.afterAll(async () => {
    if (judge?.id) {
      await deleteUser(judge.id);
    }
  });

  test('orders the samples and scores one with the bars', async ({ page, browser }) => {
    test.setTimeout(150_000);

    await loginAsOrganizer(page);
    const name = `E2E Bars ${crypto.randomUUID()}`;
    const competitionId = await createCompetition(page, name);
    await defineCategory(page, competitionId, 'Estilos clásicos', SETUP_STYLES);
    await publishWithJudges(page, browser, competitionId, [judge]);
    await registerBeersOfNewBrewer(page, browser, competitionId);
    const byStyle = await blindCodesByStyle(page, competitionId);
    const blindCodes = SETUP_STYLES.slice(0, 2).map((style) => byStyle.get(style)![0]);

    await page.goto(`/organizer/competitions/${competitionId}/tables`);
    await addTable(page, 'Mesa 1');
    const table = page
      .locator('article.mesa-card')
      .filter({ has: page.getByRole('heading', { level: 3, name: 'Mesa 1', exact: true }) });
    await expect(table).toHaveAttribute('data-table-id', /.+/);
    const tableId = (await table.getAttribute('data-table-id'))!;
    for (const blindCode of blindCodes) {
      await dropBeerOnTable(page, blindCode, page.locator(`#beers-${tableId}`));
    }
    const seats = page.locator(`#judges-${tableId}`);
    await pointerDrag(page, judgeSeat(page, judge.name), seats);
    await expect(judgeSeat(seats, judge.name)).toBeVisible();

    await page.goto('/organizer/dashboard');
    const row = page.locator('li.competition-list-row').filter({ hasText: name });
    await row.getByRole('button', { name: 'Iniciar evaluación', exact: true }).click();
    await page
      .getByRole('alertdialog', { name: 'Confirmar cambio de estado' })
      .getByRole('button', { name: 'Confirmar', exact: true })
      .click();
    await expect(row.locator('.badge')).toHaveText('En evaluación');

    const context = await browser.newContext({ viewport: PHONE, hasTouch: true });
    try {
      const phone = await context.newPage();
      await loginAsJudge(phone, judge.email, judge.password);
      await expect(phone.getByRole('link', { name: /Mesa 1/ })).toContainText('En evaluación');
      await expectFitsPhone(phone);
      await expectNoA11yViolations(phone, 'tables');

      // --- US85: before and after fixing the order ---
      await phone.getByRole('link', { name: /Mesa 1/ }).tap();
      const codes = phone.locator('.sample-blind-code');
      await expect(codes).toHaveCount(2);
      const [first, second] = await codes.allInnerTexts();
      await expectFitsPhone(phone);
      await expectNoA11yViolations(phone, 'order not fixed');
      await phone.getByRole('button', { name: `Bajar ${first}` }).tap();
      await expect(codes).toHaveText([second, first]);

      await phone.getByRole('button', { name: 'Fijar orden' }).tap();
      const dialog = phone.getByRole('alertdialog', { name: 'Confirmar fijar orden' });
      await expectNoA11yViolations(phone, 'confirmation');
      await dialog.getByRole('button', { name: 'Confirmar fijar orden' }).tap();
      await expect(phone.locator('li.sample-row').nth(1)).toContainText('Bloqueada');
      await expectFitsPhone(phone);
      await expectNoA11yViolations(phone, 'order fixed');

      // --- US84: nothing is scored until the judge says so ---
      await phone.getByRole('link', { name: 'Evaluar' }).tap();
      const appearance = await openSection(phone, 'Apariencia');
      await expect(appearance.section).toContainText('Sin puntuar');
      await expect(appearance.bar).toHaveAttribute('aria-valuetext', 'Sin puntuar, máximo 3');
      await expectNoA11yViolations(phone, 'not scored');

      // A 0 by touch: a tap where the bar already is.
      await tapBar(appearance.bar, 'start');
      await expect(appearance.section).toContainText('0/3');
      await appearance.section.getByLabel('Comentario').fill(COMMENT);

      // By touch, on the last point of the widest range.
      const flavor = await openSection(phone, 'Sabor');
      await expect(flavor.section).toContainText('Sin puntuar');
      await tapBar(flavor.bar, 'end');
      await expect(flavor.section).toContainText('20/20');
      await flavor.section.getByLabel('Comentario').fill(COMMENT);

      // By keyboard, also a 0.
      const aroma = await openSection(phone, 'Aroma');
      await aroma.bar.focus();
      await phone.keyboard.press('Home');
      await expect(aroma.section).toContainText('0/12');
      await phone.keyboard.press('ArrowRight');
      await phone.keyboard.press('ArrowRight');
      await expect(aroma.bar).toHaveAttribute('aria-valuetext', '2 de 12');
      await aroma.section.getByLabel('Comentario').fill(COMMENT);

      const mouthfeel = await openSection(phone, 'Sensación en boca');
      await mouthfeel.bar.fill('4');
      await mouthfeel.section.getByLabel('Comentario').fill(COMMENT);

      // Only the score is missing.
      const overall = await openSection(phone, 'Impresión general');
      await overall.section.getByLabel('Comentario').fill(`${COMMENT} Overall.`);
      await phone.getByRole('button', { name: 'Resumen' }).tap();
      const send = phone.getByRole('button', { name: 'Enviar evaluación' });
      const overallRow = phone.locator('.review-row').filter({ hasText: 'Impresión general' });
      await expect(overallRow).toContainText('Sin puntuar');
      await expect(send).toBeDisabled();
      await expectNoA11yViolations(phone, 'summary');

      // The draft keeps both a 0 and a section that is not scored.
      await waitForDraftWithComments(phone, [`${COMMENT} Overall.`]);
      await phone.reload();
      await expect((await openSection(phone, 'Apariencia')).section).toContainText('0/3');
      const again = await openSection(phone, 'Impresión general');
      await expect(again.section).toContainText('Sin puntuar');

      await again.bar.fill('7');
      await phone.getByRole('button', { name: 'Resumen' }).tap();
      const [submitted] = await Promise.all([
        phone.waitForResponse(
          (response) =>
            response.request().method() === 'POST' && response.url().endsWith('/evaluations'),
        ),
        send.tap(),
      ]);
      expect(submitted.status()).toBe(201);
      expect(submitted.request().postDataJSON().scores).toEqual({
        aroma: 2,
        appearance: 0,
        flavor: 20,
        mouthfeel: 4,
        overall: 7,
      });
    } finally {
      await context.close();
    }
  });
});

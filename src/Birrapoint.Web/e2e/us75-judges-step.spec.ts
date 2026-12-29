import AxeBuilder from '@axe-core/playwright';
import { test, expect, Page } from '@playwright/test';
import { loginAsOrganizer } from './support/auth';
import {
  acceptApplication,
  applyAsJudge,
  madridDay,
  openJudgesStep,
  publicLink,
  publishWithOpenRegistration,
} from './support/judges';
import { createJudgeUser, deleteUser, ProvisionedJudge } from './support/keycloak-admin';
import {
  createCompetition,
  defineCategory,
  setRegistrationWindow,
} from './support/organizer-wizard';

// quickstart.md scenario 75 (US75, US76): the organizer gets judges by sharing the public link.

async function assertNoA11yViolations(page: Page): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, JSON.stringify(results.violations, null, 2)).toEqual([]);
}

test.describe('US75 — get judges by sharing the competition', () => {
  let judge: ProvisionedJudge;

  test.beforeAll(async () => {
    judge = await createJudgeUser(`us75-judge-${crypto.randomUUID()}@birrapoint.local`);
  });

  test.afterAll(async () => {
    if (judge?.id) {
      await deleteUser(judge.id);
    }
  });

  test('the organizer copies the link and a judge applies with it after registration is extended', async ({
    page,
    browser,
    context,
  }) => {
    test.setTimeout(120_000);
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    await loginAsOrganizer(page);
    const id = await createCompetition(page, `E2E Judges Step ${crypto.randomUUID()}`);

    // --- A draft explains when judges can apply, and does not block moving on ---
    await openJudgesStep(page, id);
    await expect(page.getByText('cuando publiques la competición')).toBeVisible();
    await expect(publicLink(page)).toHaveCount(0);
    await assertNoA11yViolations(page);
    await page.getByRole('button', { name: 'Siguiente' }).click();
    await expect(page).toHaveURL(/step=6$/);

    await defineCategory(page, id, 'Estilos clásicos', ['21A']);

    // --- Published: the link is copied, and nothing of the old ways is left ---
    await publishWithOpenRegistration(page, id);
    await openJudgesStep(page, id);
    const url = (await publicLink(page).innerText()).trim();
    await page.getByRole('button', { name: 'Copiar enlace' }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Enlace copiado' })).toBeVisible();
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(url);
    await expect(page.getByText(/\.xlsx|Notificar|invitaci/i)).toHaveCount(0);
    await assertNoA11yViolations(page);

    // --- Registration over: nobody can apply until its end date is extended ---
    await setRegistrationWindow(page, id, madridDay(-30), madridDay(-1));
    const visitor = await browser.newPage();
    await visitor.goto(url);
    await expect(visitor.getByRole('heading', { level: 1 })).toBeVisible();
    await expect(visitor.getByRole('button', { name: 'Inscribirme como juez' })).toHaveCount(0);
    await visitor.close();

    await setRegistrationWindow(page, id, madridDay(-30), madridDay(30));
    await applyAsJudge(browser, url, judge);
    await openJudgesStep(page, id);
    await acceptApplication(page, judge.email);

    // --- The old management address does not exist ---
    await page.goto(`/organizer/competitions/${id}/judges`);
    await expect(page).not.toHaveURL(/\/judges$/);
  });
});

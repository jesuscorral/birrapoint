import AxeBuilder from '@axe-core/playwright';
import { test, expect, Page } from '@playwright/test';
import { captureBearerToken } from './support/api';
import { loginAsOrganizer } from './support/auth';
import { beerName, brewersLink, openBeersStep, registerBeers } from './support/brewers';
import { API_BASE_URL } from './support/env';
import { publishWithOpenRegistration } from './support/judges';
import { createUserWithoutRole, deleteUser } from './support/keycloak-admin';
import { blindCodesByStyle, createCompetition, defineCategory } from './support/organizer-wizard';

// quickstart.md scenario 77 (US77, US78): the organizer gets beers by sharing the public link.

const CATEGORY = 'Estilos clásicos';

async function assertNoA11yViolations(page: Page): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, JSON.stringify(results.violations, null, 2)).toEqual([]);
}

test.describe('US77 — see the registered beers and share the link', () => {
  let brewer: { id: string; email: string; password: string };

  test.beforeAll(async () => {
    brewer = await createUserWithoutRole(`us77-brewer-${crypto.randomUUID()}@birrapoint.local`);
  });

  test.afterAll(async () => {
    if (brewer?.id) {
      await deleteUser(brewer.id);
    }
  });

  test(
    'the organizer copies the link, a brewer registers with it and the beers are listed',
    { tag: '@smoke' },
    async ({ page, browser, context }) => {
      test.setTimeout(120_000);
      await context.grantPermissions(['clipboard-read', 'clipboard-write']);
      await loginAsOrganizer(page);
      const name = `E2E Beers Step ${crypto.randomUUID()}`;
      const id = await createCompetition(page, name);
      await defineCategory(page, id, CATEGORY, ['21A', '20C']);

      // --- A draft explains when brewers can register, and does not block moving on ---
      await openBeersStep(page, id);
      await expect(page.getByText('cuando publiques la competición')).toBeVisible();
      await expect(brewersLink(page)).toHaveCount(0);
      await expect(page.getByText('Todavía no hay cervezas inscritas')).toBeVisible();
      await assertNoA11yViolations(page);
      await page.getByRole('button', { name: 'Siguiente' }).click();
      await expect(page).toHaveURL(/step=5$/);

      // --- Published: the link is copied, and nothing of the import is left ---
      await publishWithOpenRegistration(page, id);
      await openBeersStep(page, id);
      const url = (await brewersLink(page).innerText()).trim();
      await page.getByRole('button', { name: 'Copiar enlace' }).click();
      await expect(page.getByRole('status').filter({ hasText: 'Enlace copiado' })).toBeVisible();
      expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(url);
      await expect(page.getByText(/\.xlsx|importa/i)).toHaveCount(0);
      const token = await captureBearerToken(page, () => page.reload());
      const removed = await page.request.post(
        `${API_BASE_URL}/api/v1/competitions/${id}/imports/beers`,
        { headers: { Authorization: token } },
      );
      expect(removed.status()).toBe(404);

      // --- Two beers registered with the link are listed ---
      await registerBeers(browser, url, brewer, [{ style: '21A' }, { style: '20C' }]);
      const byStyle = await blindCodesByStyle(page, id);
      await expect(page.getByRole('heading', { name: 'Cervezas inscritas (2)' })).toBeVisible();
      for (const style of ['21A', '20C']) {
        const row = page.getByRole('row').filter({ hasText: byStyle.get(style)![0] });
        await expect(row).toContainText(beerName(style));
        await expect(row).toContainText(CATEGORY);
      }
      await assertNoA11yViolations(page);

      // --- In evaluation the link is gone and the list stays ---
      await page.goto('/organizer/dashboard');
      const row = page.locator('li.competition-list-row').filter({ hasText: name });
      await row.getByRole('button', { name: 'Start evaluation', exact: true }).click();
      await page
        .getByRole('alertdialog', { name: 'Confirm advance competition state' })
        .getByRole('button', { name: 'Confirm', exact: true })
        .click();
      await expect(row.locator('.badge')).toHaveText('InEvaluation');
      await openBeersStep(page, id);
      await expect(brewersLink(page)).toHaveCount(0);
      await expect(page.getByRole('heading', { name: 'Cervezas inscritas (2)' })).toBeVisible();
    },
  );
});

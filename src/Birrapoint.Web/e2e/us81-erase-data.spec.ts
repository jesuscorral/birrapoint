import AxeBuilder from '@axe-core/playwright';
import { test, expect, Browser, Page } from '@playwright/test';
import {
  login,
  loginAsJudge,
  loginAsOrganizer,
  goToLogin,
  submitKeycloakLogin,
} from './support/auth';
import { beerName, openBeersStep, registerBeers } from './support/brewers';
import { openJudgesStep, publicLink, publishWithJudges } from './support/judges';
import {
  createJudgeUser,
  createUserWithoutRole,
  deleteUserByEmail,
} from './support/keycloak-admin';
import { createCompetition, defineCategory } from './support/organizer-wizard';

// quickstart.md scenario 81 (US81, US82): a person erases their data from "Ajustes".

async function expectNoViolations(page: Page): Promise<void> {
  const { violations } = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(violations).toEqual([]);
}

async function inOwnSession(
  browser: Browser,
  action: (page: Page) => Promise<void>,
): Promise<void> {
  const context = await browser.newContext({ viewport: { width: 390, height: 844 } });
  try {
    await action(await context.newPage());
  } finally {
    await context.close();
  }
}

test('a judge and a brewer erase their data with the keyboard and lose their accounts', async ({
  page,
  browser,
}) => {
  test.setTimeout(180_000);
  const suffix = crypto.randomUUID();
  const judge = await createJudgeUser(`erase-judge-${suffix}@birrapoint.local`);
  const brewer = await createUserWithoutRole(`erase-brewer-${suffix}@birrapoint.local`);
  try {
    const name = `E2E Erase ${suffix}`;
    await loginAsOrganizer(page);
    const id = await createCompetition(page, name);
    await defineCategory(page, id, 'Estilos clásicos', ['21A']);
    await publishWithJudges(page, browser, id, [judge]);
    const url = (await publicLink(page).innerText()).trim();
    await registerBeers(browser, url, brewer, [{ style: '21A' }], 'Persona Que Se Va');

    await inOwnSession(browser, async (own) => {
      await loginAsJudge(own, judge.email, judge.password);
      await own.goto('/settings');
      await own.getByRole('button', { name: 'Ver qué se borra' }).focus();
      await own.keyboard.press('Enter');
      await expect(own.getByRole('heading', { name: 'Borrar mis datos' })).toBeFocused();
      const section = own.getByRole('region', { name: 'Borrar mis datos' });
      await expect(section).toContainText(`${name}: dejas de ser juez.`);
      await expectNoViolations(own);

      // Without the word nothing happens, and the focus says where to write it.
      const word = own.getByRole('textbox', { name: /Escribe BORRAR para confirmar/ });
      await word.focus();
      await own.keyboard.press('Enter');
      await expect(section).toContainText('Escribe BORRAR, en mayúsculas.');
      await expect(word).toBeFocused();
      await own.keyboard.type('BORRAR');
      await own.keyboard.press('Enter');

      await own.waitForURL('**/cuenta-borrada');
      await expect(own.getByRole('heading', { name: 'Hemos borrado tus datos' })).toBeVisible();
      await expectNoViolations(own);
    });

    await inOwnSession(browser, async (own) => {
      await login(own, brewer.email, brewer.password, '**/brewer/entries');
      await own.goto('/settings');
      await own.getByRole('button', { name: 'Ver qué se borra' }).click();
      await expect(own.getByRole('region', { name: 'Borrar mis datos' })).toContainText(
        `${name}: se retira 1 cerveza.`,
      );
      await own.getByRole('textbox', { name: /Escribe BORRAR para confirmar/ }).fill('BORRAR');
      await own.getByRole('button', { name: 'Borrar mis datos para siempre' }).click();
      await own.waitForURL('**/cuenta-borrada');
    });

    // The account goes in the background, so the sign-in is tried until it is refused.
    await inOwnSession(browser, async (own) => {
      await expect(async () => {
        await own.context().clearCookies();
        await goToLogin(own);
        await submitKeycloakLogin(own, judge.email, judge.password);
        await expect(own.locator('#kc-form-login')).toBeVisible({ timeout: 3_000 });
      }).toPass({ timeout: 30_000 });
    });

    await openJudgesStep(page, id);
    const applications = page.getByRole('region', { name: 'Solicitudes de jueces' });
    await expect(applications).toContainText('Juez anónimo');
    await expect(applications).not.toContainText(judge.email);
    await openBeersStep(page, id);
    await expect(page.locator('main')).toContainText('Participante eliminado');
    await expect(page.locator('main')).not.toContainText(brewer.email);
    await expect(page.locator('main')).not.toContainText('Persona Que Se Va');
    await expect(page.locator('main')).not.toContainText(beerName('21A'));
  } finally {
    await deleteUserByEmail(judge.email);
    await deleteUserByEmail(brewer.email);
  }
});

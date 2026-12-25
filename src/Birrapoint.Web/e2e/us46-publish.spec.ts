import { test, expect, Page, Locator } from '@playwright/test';
import { goToLogin, submitKeycloakLogin } from './support/auth';
import { BASE_URL } from './support/env';
import {
  createCompetition,
  defineCategory,
  setRegistrationWindow,
} from './support/organizer-wizard';

// quickstart.md scenario 46 (US46-US48): publishing is refused while something required is missing,
// then gives a public link; a signed-out visitor goes from the welcome page to the listing and the
// detail; the registration actions follow the window (FR-194); an unknown slug is "not found".

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

const CATEGORY_NAME = 'Estilos clásicos';

function uniqueCompetitionName(label: string): string {
  return `E2E Publish ${label} ${Date.now()}-${crypto.randomUUID()}`;
}

// Registration days are calendar days in Spain (spec, Edge Cases).
function madridDay(offsetDays: number): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Madrid' }).format(
    new Date(Date.now() + offsetDays * 24 * 60 * 60 * 1000),
  );
}

function competitionRow(page: Page, name: string): Locator {
  return page.locator('li.competition-list-row').filter({ hasText: name });
}

async function publish(page: Page, competitionName: string): Promise<void> {
  await competitionRow(page, competitionName)
    .getByRole('button', { name: 'Publicar', exact: true })
    .click();

  const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
  await expect(dialog.getByRole('heading', { name: 'Publicar', exact: true })).toBeVisible();
  await expect(dialog).toContainText(`This moves "${competitionName}" to`);
  // FR-182: the confirmation says the competition becomes publicly visible.
  await expect(dialog).toContainText(/p[uú]blic/i);
  await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
  await expect(dialog).not.toBeVisible();
}

test.describe('US46-US48 — publish a competition and browse it signed out', () => {
  test.use({ permissions: ['clipboard-read', 'clipboard-write'] });

  test('refuses an incomplete draft, publishes the completed one and shows it on the public pages', async ({
    page,
    browser,
  }) => {
    test.setTimeout(120_000);

    const name = uniqueCompetitionName('Listed');
    const draftName = uniqueCompetitionName('Hidden');

    await goToLogin(page);
    await submitKeycloakLogin(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);
    await page.waitForURL('**/organizer/dashboard');

    await createCompetition(page, draftName);
    const competitionId = await createCompetition(page, name);

    // --- Incomplete draft: every missing item at once, and the state does not change (FR-183) ---
    await page.goto('/organizer/dashboard');
    await publish(page, name);

    const refusal = page.getByRole('alert');
    await expect(refusal).toContainText(/inicio de inscripci|registration start/i);
    await expect(refusal).toContainText(/fin de inscripci|registration end/i);
    await expect(refusal).toContainText(/categor/i);
    const row = competitionRow(page, name);
    await expect(row.locator('.badge')).toHaveText('Draft');
    await expect(row.locator('a[href*="/concursos/"]')).toHaveCount(0);

    // --- Complete it, publish it and copy the link (FR-186) ---
    await defineCategory(page, competitionId, CATEGORY_NAME, ['21A']);
    await setRegistrationWindow(page, competitionId, madridDay(-30), madridDay(30));

    await page.goto('/organizer/dashboard');
    await publish(page, name);
    await expect(row.locator('.badge')).toHaveText('Active');

    const publicLink = row.locator('a[href*="/concursos/"]');
    await expect(publicLink).toBeVisible();
    const href = await publicLink.getAttribute('href');
    const publicUrl = new URL(href!, BASE_URL).toString();

    await row.getByRole('button', { name: /copiar|copy/i }).click();
    // FR-186: the confirmation sits in a live region, so it is announced to screen readers.
    await expect(
      row.locator('[aria-live="polite"], [role="status"]').filter({ hasText: /copiad|copied/i }),
    ).toBeVisible();
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(publicUrl);

    // --- Signed out: welcome -> listing -> detail, in two clicks (SC-068) ---
    const visitorContext = await browser.newContext();
    const visitor = await visitorContext.newPage();
    try {
      await visitor.goto('/');
      await visitor.getByRole('link', { name: /concurso|competicion/i }).click();
      await expect(visitor).toHaveURL(/\/concursos$/);

      const listed = visitor.getByRole('listitem').filter({ hasText: name });
      await expect(listed).toContainText('Salón de Actos, Madrid');
      await expect(listed).toContainText(/abiert/i);
      await expect(visitor.getByText(draftName)).toHaveCount(0);

      await listed.getByRole('link', { name }).click();
      await expect(visitor).toHaveURL(publicUrl);
      await expect(visitor.getByRole('heading', { name })).toBeVisible();
      await expect(visitor.getByText(CATEGORY_NAME)).toBeVisible();
      await expect(visitor.getByText(/21A/)).toBeVisible();

      // --- Open window: both actions, and each only announces what is coming (FR-194) ---
      for (const action of ['Inscribirme como juez', 'Inscribir cervezas']) {
        await visitor.goto(publicUrl);
        await visitor.getByRole('button', { name: action }).click();
        await expect(
          visitor
            .getByRole('status')
            .or(visitor.getByRole('alert'))
            .or(visitor.getByRole('dialog'))
            .or(visitor.getByRole('alertdialog'))
            .filter({ hasText: /disponible[^.]*pronto|pronto[^.]*disponible/i }),
        ).toBeVisible();
        await expect(visitor).toHaveURL(publicUrl);
      }

      // --- Closed window: moving the dates is allowed, and neither action remains ---
      await setRegistrationWindow(page, competitionId, madridDay(-30), madridDay(-1));
      await visitor.goto(publicUrl);
      await expect(visitor.getByRole('heading', { name })).toBeVisible();
      await expect(visitor.getByText(/cerrad/i).first()).toBeVisible();
      await expect(visitor.getByRole('button', { name: 'Inscribirme como juez' })).toHaveCount(0);
      await expect(visitor.getByRole('button', { name: 'Inscribir cervezas' })).toHaveCount(0);

      // --- Unknown slug (FR-188) ---
      await visitor.goto(`/concursos/no-existe-${crypto.randomUUID()}`);
      await expect(
        visitor.getByRole('heading', { name: /no (se ha )?encontrad|no encontramos|no existe/i }),
      ).toBeVisible();
    } finally {
      await visitorContext.close();
    }
  });
});

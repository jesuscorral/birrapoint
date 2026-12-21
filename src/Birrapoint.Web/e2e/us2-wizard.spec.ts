import { test, expect, Page } from '@playwright/test';
import { goToLogin, submitKeycloakLogin } from './support/auth';

// quickstart.md scenario 2 / spec.md US2 (FR-007, FR-008): create a competition, leave step 2
// via "Save Draft", reopen — Draft state persisted, wizard resumes with data intact, and "Next"
// stays disabled until name/venue/dates are valid.

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

function uniqueCompetitionName(): string {
  return `E2E Wizard Comp ${Date.now()}-${crypto.randomUUID()}`;
}

test.describe('US2 — competition creation wizard with drafts', () => {
  test.beforeEach(async ({ page }) => {
    await goToLogin(page);
    await submitKeycloakLogin(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);
    await page.waitForURL('**/organizer/dashboard');
  });

  test('Next stays disabled until name/venue/dates are valid, then create → save draft → reopen resumes with data intact', async ({
    page,
  }) => {
    const name = uniqueCompetitionName();
    const venue = 'Salón de Actos, Madrid';
    const startDate = '2026-09-01';
    const endDate = '2026-09-03';
    const description = 'E2E-authored competition for US2 wizard draft verification.';
    const entryLimit = '50';
    const registrationStart = '2026-08-01';
    const registrationEnd = '2026-08-20';

    await page.goto('/organizer/competitions/new');

    const nextButton = page.getByRole('button', { name: 'Siguiente' });

    // FR-007: required fields empty → Next disabled.
    await expect(nextButton).toBeDisabled();

    await page.getByLabel('Nombre de la competición').fill(name);
    await expect(nextButton).toBeDisabled();

    await page.getByLabel('Sede / ubicación').fill(venue);
    await expect(nextButton).toBeDisabled();

    await page.getByLabel('Fecha de inicio').fill(startDate);
    await expect(nextButton).toBeDisabled();

    // endDate before startDate → still invalid (endBeforeStart cross-field validator).
    await page.getByLabel('Fecha de fin').fill('2026-08-01');
    await expect(nextButton).toBeDisabled();

    await page.getByLabel('Fecha de fin').fill(endDate);
    await expect(nextButton).toBeEnabled();

    await nextButton.click();

    // Basics step creates the competition and the wizard swaps the URL via Location.replaceState.
    await page.waitForURL(/\/organizer\/competitions\/[0-9a-fA-F-]{36}(\?step=\d)?$/);
    // Bare id URL: the wizard's own ?step= tracking would otherwise resume step 2 on reload.
    const competitionUrl = new URL(page.url()).origin + new URL(page.url()).pathname;

    // Step 2 (Details) now renders.
    const saveDraftButton = page.getByRole('button', { name: 'Guardar borrador' });
    await expect(saveDraftButton).toBeVisible();

    await page.getByLabel('Descripción').fill(description);
    await page.getByLabel('Límite de inscripciones').fill(entryLimit);
    await page.getByLabel('Inicio de inscripciones').fill(registrationStart);
    await page.getByLabel('Fin de inscripciones').fill(registrationEnd);

    await saveDraftButton.click();

    // FR-008: "Guardar borrador" saves and leaves the wizard for the dashboard, where the draft is
    // listed.
    await page.waitForURL('**/organizer/dashboard');
    await expect(page.getByText(name)).toBeVisible();

    // "Reopen": full reload at the same competition URL, as quickstart scenario 2 describes.
    await page.goto(competitionUrl);
    await page.waitForURL(competitionUrl);

    // A full reload always starts the wizard back on step 1 (Basics), repopulated from
    // GetCompetition via the route's :id param.
    await expect(page.getByLabel('Nombre de la competición')).toHaveValue(name);
    await expect(page.getByLabel('Sede / ubicación')).toHaveValue(venue);
    await expect(page.getByLabel('Fecha de inicio')).toHaveValue(startDate);
    await expect(page.getByLabel('Fecha de fin')).toHaveValue(endDate);

    // Basics data was intact and valid, so Next is enabled again without re-entering anything.
    await expect(nextButton).toBeEnabled();
    await nextButton.click();

    // Step 2's previously saved data is also intact after reopening (no navigation: clicking
    // Next again on an already-persisted competition just advances currentStep client-side).
    await expect(page.getByLabel('Descripción')).toHaveValue(description);
    await expect(page.getByLabel('Límite de inscripciones')).toHaveValue(entryLimit);
    await expect(page.getByLabel('Inicio de inscripciones')).toHaveValue(registrationStart);
    await expect(page.getByLabel('Fin de inscripciones')).toHaveValue(registrationEnd);
  });
});

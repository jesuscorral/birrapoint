import { expect } from '@playwright/test';
import type { Browser, Locator, Page } from '@playwright/test';
import { submitKeycloakLogin } from './auth';
import type { ProvisionedJudge } from './keycloak-admin';
import { goToWizardStep, setRegistrationWindow, WIZARD_STEPS } from './organizer-wizard';

// Judges apply on the public page and the organizer accepts them (FR-326). There is no other way
// to get a judge, so every spec that needs one goes through here.

/** A day relative to today, in the calendar of Spain, which is what registration days use. */
export function madridDay(offsetDays: number): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Madrid' }).format(
    new Date(Date.now() + offsetDays * 24 * 60 * 60 * 1000),
  );
}

/** Publishes a draft from the dashboard with registration open. */
export async function publishWithOpenRegistration(
  page: Page,
  competitionId: string,
): Promise<void> {
  await setRegistrationWindow(page, competitionId, madridDay(-30), madridDay(30));
  await page.goto('/organizer/dashboard');
  // By href prefix: the rest of the address changes with the state.
  const row = page
    .locator('li.competition-list-row')
    .filter({ has: page.locator(`a[href^="/organizer/competitions/${competitionId}"]`) });
  await row.getByRole('button', { name: 'Publicar', exact: true }).click();
  await page
    .getByRole('alertdialog', { name: 'Confirm advance competition state' })
    .getByRole('button', { name: 'Confirm', exact: true })
    .click();
  await expect(row.locator('.badge')).toHaveText('Active');
}

export async function openJudgesStep(page: Page, competitionId: string): Promise<void> {
  await page.goto(`/organizer/competitions/${competitionId}`);
  await goToWizardStep(page, competitionId, WIZARD_STEPS.judges);
  await expect(page.getByRole('heading', { name: 'Solicitudes de jueces' })).toBeVisible();
}

/** The address to share, as the judges step shows it. */
export function publicLink(page: Page): Locator {
  return page.getByRole('region', { name: 'Enlace para los jueces' }).getByRole('link');
}

/** Sends the application of a judge from the public page, in a session of its own. */
export async function applyAsJudge(
  browser: Browser,
  competitionUrl: string,
  judge: Pick<ProvisionedJudge, 'email' | 'password'>,
): Promise<void> {
  const context = await browser.newContext();
  try {
    const page = await context.newPage();
    await page.goto(competitionUrl);
    await page.getByRole('button', { name: 'Inscribirme como juez' }).click();
    await submitKeycloakLogin(page, judge.email, judge.password);
    await page.getByRole('button', { name: 'Enviar solicitud' }).click();
    await expect(page.getByRole('region', { name: 'Tu solicitud' })).toContainText(
      'Estado: Pendiente',
    );
  } finally {
    await context.close();
  }
}

/** Accepts the pending application of that email. The judges step must be open. */
export async function acceptApplication(page: Page, email: string): Promise<void> {
  const row = page
    .getByRole('region', { name: 'Solicitudes de jueces' })
    .getByRole('row')
    .filter({ hasText: email });
  await row.getByRole('button', { name: /^Aceptar a/ }).click();
  await expect(row).toContainText('Aceptada');
}

/** Publishes the draft and leaves the given judges accepted in it, ready to be seated. */
export async function publishWithJudges(
  page: Page,
  browser: Browser,
  competitionId: string,
  judges: Pick<ProvisionedJudge, 'email' | 'password'>[],
): Promise<void> {
  await publishWithOpenRegistration(page, competitionId);
  await openJudgesStep(page, competitionId);
  const url = (await publicLink(page).innerText()).trim();
  await Promise.all(judges.map((judge) => applyAsJudge(browser, url, judge)));

  await openJudgesStep(page, competitionId);
  for (const judge of judges) {
    await acceptApplication(page, judge.email);
  }
}

import { expect } from '@playwright/test';
import type { Browser, Locator, Page } from '@playwright/test';
import { submitKeycloakLogin } from './auth';
import { createUserWithoutRole, deleteUser } from './keycloak-admin';
import { goToWizardStep, WIZARD_STEPS } from './organizer-wizard';

// Brewers register their beers on the public page (FR-334). There is no other way to get a beer
// into a competition, so every spec that needs one goes through here.

export interface BeerToRegister {
  style: string;
  /** Email of somebody who helped with the beer. */
  collaborator?: string;
}

export interface Brewer {
  email: string;
  password: string;
}

/** The three styles most specs set up: one beer each. */
export const SETUP_STYLES = ['21A', '20C', '1A'];

export const beerName = (style: string): string => `Cerveza ${style}`;

export async function openBeersStep(page: Page, competitionId: string): Promise<void> {
  await page.goto(`/organizer/competitions/${competitionId}`);
  await goToWizardStep(page, competitionId, WIZARD_STEPS.beers);
  await expect(page.getByRole('heading', { name: /^Cervezas inscritas \(\d+\)/ })).toBeVisible();
}

/** The address to share, as the beers step shows it. */
export function brewersLink(page: Page): Locator {
  return page.getByRole('region', { name: 'Enlace para los cerveceros' }).getByRole('link');
}

/** Registers the beers from the public page, in a session of its own. */
export async function registerBeers(
  browser: Browser,
  competitionUrl: string,
  brewer: Brewer,
  beers: BeerToRegister[],
  fullName = 'Ana Gómez',
): Promise<void> {
  const context = await browser.newContext();
  try {
    const page = await context.newPage();
    await page.goto(competitionUrl);
    await page.getByRole('button', { name: 'Inscribir cervezas' }).click();
    await submitKeycloakLogin(page, brewer.email, brewer.password);

    await page.getByRole('textbox', { name: 'Nombre y apellidos', exact: true }).fill(fullName);
    for (const [index, beer] of beers.entries()) {
      if (index > 0) {
        await page.getByRole('button', { name: 'Añadir otra cerveza' }).click();
      }
      const group = page.getByRole('group', { name: `Cerveza ${index + 1}`, exact: true });
      const textbox = (name: string) => group.getByRole('textbox', { name, exact: true });
      await textbox('Nombre de la cerveza').fill(beerName(beer.style));
      // The specs define a single category, after the empty choice.
      await group
        .getByRole('combobox', { name: 'Categoría', exact: true })
        .selectOption({ index: 1 });
      await group.getByRole('combobox', { name: 'Estilo', exact: true }).selectOption(beer.style);
      await textbox('Alcohol (% vol.)').fill('6,2');
      if (beer.collaborator) {
        await group.getByText('Datos opcionales').click();
        await textbox('Correos de colaboradores').fill(beer.collaborator);
      }
    }
    await page.getByRole('checkbox', { name: 'He leído y acepto el texto de privacidad' }).check();
    await page.getByRole('button', { name: 'Enviar inscripción' }).click();
    await expect(page.getByRole('heading', { name: 'Cervezas registradas' })).toBeVisible();
  } finally {
    await context.close();
  }
}

/**
 * Has a new brewer register the beers in a published competition and returns their email. The
 * account is deleted afterwards: the competition keeps what it needs.
 */
export async function registerBeersOfNewBrewer(
  page: Page,
  browser: Browser,
  competitionId: string,
  beers: BeerToRegister[] = SETUP_STYLES.map((style) => ({ style })),
  fullName?: string,
): Promise<string> {
  await openBeersStep(page, competitionId);
  const url = (await brewersLink(page).innerText()).trim();
  const brewer = await createUserWithoutRole(`brewer-${crypto.randomUUID()}@birrapoint.local`);
  try {
    await registerBeers(browser, url, brewer, beers, fullName);
  } finally {
    await deleteUser(brewer.id);
  }
  return brewer.email;
}

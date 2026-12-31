import { expect } from '@playwright/test';
import type { Locator, Page } from '@playwright/test';

// The organizer's side of the setup that most specs share, through the competition wizard.
//
// Note for whoever changes the wizard next: these helpers arrange preconditions. They deliberately
// assert only enough to fail loudly at the right step; the specs that call them own the real
// assertions.

/** Wizard step numbers, in the order the stepper renders them. */
export const WIZARD_STEPS = {
  basics: 'Datos básicos',
  details: 'Detalles',
  styles: 'Estilos',
  beers: 'Cervezas',
  judges: 'Jueces',
  tables: 'Mesas',
} as const;

export type WizardStep = (typeof WIZARD_STEPS)[keyof typeof WIZARD_STEPS];

/**
 * Jumps straight to a wizard step. The stepper allows this for any step once the competition
 * exists (`canJumpTo`), so specs never have to walk through steps they do not care about.
 */
export async function goToWizardStep(
  page: Page,
  competitionId: string,
  step: WizardStep,
): Promise<void> {
  if (!page.url().includes(`/organizer/competitions/${competitionId}`)) {
    await page.goto(`/organizer/competitions/${competitionId}`);
  }
  // The stepper button's accessible name is its marker (a number, or a tick once complete)
  // followed by the label, so match on the label rather than the whole string.
  await page.getByRole('button', { name: new RegExp(step) }).click();
}

/**
 * Creates a competition through the wizard's Basics step and returns its persisted id, leaving it
 * in Draft. Step 1 is the only step reachable without an id, so this is every spec's entry point.
 */
export async function createCompetition(page: Page, name: string): Promise<string> {
  await page.goto('/organizer/competitions/new');

  await page.getByLabel('Nombre de la competición').fill(name);
  await page.getByLabel('Sede / ubicación').fill('Salón de Actos, Madrid');
  await page.getByLabel('Fecha de inicio').fill('2026-09-01');
  await page.getByLabel('Fecha de fin').fill('2026-09-03');

  await page.getByRole('button', { name: 'Siguiente' }).click();
  // Step 1 replaces the URL with the persisted id rather than navigating (see onBasicsSaved).
  // Query-agnostic: the wizard's own ?step= tracking (FR-061) means the URL settles on
  // `.../{id}?step=2` right after creation, not a bare id — see the code review fix on
  // competition-wizard.component.ts's onBasicsSaved/step effect.
  await page.waitForURL(/\/organizer\/competitions\/[0-9a-fA-F-]{36}(\?step=\d)?$/);

  return new URL(page.url()).pathname.split('/').pop()!;
}

/**
 * Saves the registration window on wizard step 2. Publishing is refused without both dates (FR-183).
 * The defaults are a window that closes before the competition starts.
 */
export async function setRegistrationWindow(
  page: Page,
  competitionId: string,
  start = '2026-01-01',
  end = '2026-08-31',
): Promise<void> {
  // Reload the wizard: the caller may be on another page under the same competition URL.
  await page.goto(`/organizer/competitions/${competitionId}`);
  await goToWizardStep(page, competitionId, WIZARD_STEPS.details);

  await page.getByLabel('Inicio de inscripciones').fill(start);
  await page.getByLabel('Fin de inscripciones').fill(end);

  // "Siguiente" saves only a valid form and advances either way, so wait for the save itself.
  const [response] = await Promise.all([
    page.waitForResponse(
      (candidate) =>
        candidate.request().method() === 'PUT' &&
        new URL(candidate.url()).pathname === `/api/v1/competitions/${competitionId}`,
    ),
    page.getByRole('button', { name: 'Siguiente' }).click(),
  ]);
  expect(response.status()).toBe(200);
}

/**
 * Names the competition's first category and assigns the given BJCP styles to it (wizard step 3).
 *
 * Publishing needs a category with a style, and a beer is registered in one of the styles of its
 * category (FR-053).
 */
export async function defineCategory(
  page: Page,
  competitionId: string,
  name: string,
  styleCodes: string[],
): Promise<void> {
  await goToWizardStep(page, competitionId, WIZARD_STEPS.styles);

  const panel = page.getByRole('region', { name: 'Categorías de la competición' });
  await expect(panel).toBeVisible();

  // The step always starts with one row (its Eliminar is disabled while it is the only one), so
  // this renames that row rather than adding a second.
  await panel
    .locator('.category-row')
    .first()
    .getByRole('button', { name: /^Editar/ })
    .click();
  await panel.getByLabel('Nombre de la categoría').fill(name);
  await panel.getByRole('button', { name: 'Listo' }).click();

  const catalog = page.getByRole('region', { name: 'Catálogo de estilos BJCP' });
  for (const code of styleCodes) {
    await catalog.getByLabel('Buscar estilo por código o nombre').fill(code);
    const row = catalog.locator('.style-row').filter({ hasText: new RegExp(`^${code} —`) });
    await expect(row).toHaveCount(1);
    // Option values are the category's index, and there is exactly one category here.
    await row.locator('select').selectOption('0');
  }

  // "Siguiente" saves and advances. Wait for the step to actually change: clicking it and moving
  // on immediately races the PUT, and a stepper jump while step 3 is still dirty raises the FR-007
  // modal, whose backdrop then swallows the next click.
  await page.getByRole('button', { name: 'Siguiente' }).click();
  await expect(panel).toBeHidden();
}

/** Blind codes of the registered beers, keyed by BJCP style code, as the beers step lists them. */
export async function blindCodesByStyle(
  page: Page,
  competitionId: string,
): Promise<Map<string, string[]>> {
  await page.goto(`/organizer/competitions/${competitionId}`);
  await goToWizardStep(page, competitionId, WIZARD_STEPS.beers);

  // The list also has the beers that are not in the competition any more, or not yet.
  const rows = page
    .getByRole('region', { name: /^Cervezas inscritas/ })
    .locator('tbody tr')
    .filter({ has: page.getByRole('cell', { name: 'Inscrita', exact: true }) });
  await expect(rows.first()).toBeVisible();

  const byStyle = new Map<string, string[]>();
  for (const row of await rows.all()) {
    const blindCode = (await row.getByRole('rowheader').innerText()).trim();
    // Rendered as "21A — American IPA"; the style code is everything before the dash.
    const style = row.getByRole('cell').filter({ hasText: /^\s*\w+ — / });
    const styleCode = (await style.innerText()).split('—')[0].trim();
    byStyle.set(styleCode, [...(byStyle.get(styleCode) ?? []), blindCode]);
  }
  return byStyle;
}

/** Single blind code for a style, failing loudly rather than returning undefined. */
export async function blindCodeForStyle(
  page: Page,
  competitionId: string,
  styleCode: string,
): Promise<string> {
  const byStyle = await blindCodesByStyle(page, competitionId);
  const [blindCode] = byStyle.get(styleCode) ?? [];
  if (!blindCode) {
    throw new Error(
      `No registered beer with style ${styleCode}. Found: ${[...byStyle.keys()].join(', ') || '(none)'}`,
    );
  }
  return blindCode;
}

/** The board's beer token, addressed by the accessible name nine specs pin. */
export function beerToken(scope: Page | Locator, blindCode: string): Locator {
  return scope.getByRole('button', { name: `Cerveza ${blindCode} — ver detalles`, exact: true });
}

/** The board's judge seat, addressed by the accessible name nine specs pin. */
export function judgeSeat(scope: Page | Locator, displayName: string): Locator {
  return scope.getByRole('button', { name: `Juez ${displayName} — ver detalles`, exact: true });
}

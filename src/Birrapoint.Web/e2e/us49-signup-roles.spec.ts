import { test, expect, Browser, Page } from '@playwright/test';
import { goToLogin, loginAsOrganizer, submitKeycloakLogin } from './support/auth';
import { API_BASE_URL, BASE_URL, KEYCLOAK_ORIGIN } from './support/env';
import {
  createUserWithoutRole,
  deleteUserByEmail,
  getBirraPointRoles,
} from './support/keycloak-admin';
import {
  createCompetition,
  defineCategory,
  setRegistrationWindow,
} from './support/organizer-wizard';

// quickstart.md scenario 49 (US49-US51): the button a person comes from decides the role of the
// account. Accounts are created through the real Keycloak registration form, and their effective
// realm roles are read from Keycloak.

const ORGANIZER_BUTTON = /Crear cuenta de organizador/;
const JUDGE_BUTTON = 'Inscribirme como juez';
const BREWER_BUTTON = 'Inscribir cervezas';

const JUDGE_PAGE = { path: 'juez', heading: 'Inscripción como juez' };
const BREWER_PAGE = { path: 'cervezas', heading: 'Inscripción de cervezas' };

const KEYCLOAK_URL_PATTERN = new RegExp(`^${KEYCLOAK_ORIGIN}/`);

// Every account a test creates or tries to create, deleted at the end.
const accounts: string[] = [];
let competitionName: string;
let slug: string;

// One worker, one published competition for the whole file.
test.describe.configure({ mode: 'default' });

// Keycloak rejects an address whose local part is longer than 64 characters.
function newEmail(label: string): string {
  const email = `signup-${label}-${crypto.randomUUID()}@birrapoint.local`;
  accounts.push(email);
  return email;
}

// Registration days are calendar days in Spain.
function madridDay(offsetDays: number): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Madrid' }).format(
    new Date(Date.now() + offsetDays * 24 * 60 * 60 * 1000),
  );
}

async function publishOpenCompetition(browser: Browser): Promise<void> {
  const context = await browser.newContext();
  const page = await context.newPage();
  try {
    competitionName = `E2E Signup ${Date.now()}-${crypto.randomUUID()}`;
    await loginAsOrganizer(page);
    const id = await createCompetition(page, competitionName);
    await defineCategory(page, id, 'Estilos clásicos', ['21A']);
    await setRegistrationWindow(page, id, madridDay(-30), madridDay(30));

    await page.goto('/organizer/dashboard');
    const row = page.locator('li.competition-list-row').filter({ hasText: competitionName });
    await row.getByRole('button', { name: 'Publicar', exact: true }).click();
    const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
    await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
    await expect(row.locator('.badge')).toHaveText('Active');

    const href = await row.locator('a[href*="/concursos/"]').getAttribute('href');
    slug = new URL(href!, BASE_URL).pathname.split('/').pop()!;
  } finally {
    await context.close();
  }
}

/** Fills the Keycloak registration form. Assumes the page is already on it. */
async function register(page: Page, email: string): Promise<string> {
  const password = `Signup-${crypto.randomUUID()}`;
  const form = page.locator('#kc-register-form');
  await form.locator('input[name="firstName"]').fill('Test');
  await form.locator('input[name="lastName"]').fill('Signup');
  await form.locator('input[name="email"]').fill(email);
  await form.locator('input[name="password"]').fill(password);
  await form.locator('input[name="password-confirm"]').fill(password);
  await form.locator('input[name="acceptTerms"]').check();
  await form.locator('input[type="submit"]').click();
  return password;
}

/** A judge or brewer button shows the sign-in first; follow its link to the registration. */
async function goFromSignInToRegistration(page: Page): Promise<void> {
  await expect(page.locator('#kc-form-login')).toBeVisible();
  await expect(page.locator('#kc-register-form')).toHaveCount(0);
  await page.locator('a[href*="/login-actions/registration"]').click();
  await expect(page.locator('#kc-register-form')).toBeVisible();
}

async function pressOnPublicPage(page: Page, button: string): Promise<void> {
  await page.goto(`/concursos/${slug}`);
  await page.getByRole('button', { name: button }).click();
}

async function expectRegistrationPage(page: Page, target: typeof JUDGE_PAGE): Promise<void> {
  await expect(page).toHaveURL(new RegExp(`/concursos/${slug}/${target.path}$`));
  await expect(page.getByRole('heading', { level: 1, name: target.heading })).toBeVisible();
  await expect(page.getByText(competitionName)).toBeVisible();
  await expect(
    target === JUDGE_PAGE
      ? page.getByRole('button', { name: 'Enviar solicitud' })
      : page.getByText('El formulario estará disponible pronto.'),
  ).toBeVisible();
}

/**
 * Runs the action that must end on the organizer dashboard, and proves the API already accepts the
 * role there (FR-200).
 */
async function landOnDashboard(page: Page, action: () => Promise<unknown>): Promise<void> {
  const [response] = await Promise.all([
    page.waitForResponse(
      (candidate) =>
        candidate.request().method() === 'GET' &&
        new URL(candidate.url()).pathname === '/api/v1/competitions',
    ),
    action(),
  ]);
  expect(response.status()).toBe(200);
  await expect(page).toHaveURL(/\/organizer\/dashboard$/);
}

/** Runs the steps as a signed-out person, in a browser context of their own. */
async function signedOut(browser: Browser, steps: (page: Page) => Promise<void>): Promise<void> {
  const context = await browser.newContext();
  try {
    await steps(await context.newPage());
  } finally {
    await context.close();
  }
}

async function expectPicker(page: Page, held: string[]): Promise<void> {
  await expect(page).toHaveURL(/\/select-role$/);
  for (const label of ['Organizador', 'Juez', 'Cervecero']) {
    await expect(page.getByRole('button', { name: label, exact: true })).toHaveCount(
      held.includes(label) ? 1 : 0,
    );
  }
}

function countRoleRequests(page: Page): () => number {
  let count = 0;
  page.on('request', (request) => {
    if (request.method() === 'POST' && new URL(request.url()).pathname === '/api/v1/me/roles') {
      count++;
    }
  });
  return () => count;
}

test.describe('US49-US51 — the sign-up path grants the role', () => {
  test.beforeAll(async ({ browser }) => {
    test.setTimeout(120_000);
    await publishOpenCompetition(browser);
  });

  test.afterAll(async () => {
    for (const email of accounts.splice(0)) {
      await deleteUserByEmail(email);
    }
  });

  test('the organizer button opens the registration and grants only ORGANIZER', async ({
    page,
  }) => {
    const email = newEmail('organizer');

    await page.goto('/');
    await page.getByRole('button', { name: ORGANIZER_BUTTON }).click();
    await page.waitForURL(KEYCLOAK_URL_PATTERN);
    await expect(page.locator('#kc-register-form')).toBeVisible();
    await expect(page.locator('#kc-form-login')).toHaveCount(0);

    await landOnDashboard(page, () => register(page, email));
    expect(await getBirraPointRoles(email)).toEqual(['ORGANIZER']);

    // Without BREWER, the brewer workspace sends to the own one.
    await page.goto('/brewer/entries');
    await expect(page).toHaveURL(/\/organizer\/dashboard$/);
  });

  test(
    'the beer button grants only BREWER and lands on the beer registration',
    { tag: '@smoke' },
    async ({ page, browser }) => {
      const email = newEmail('brewer');

      await pressOnPublicPage(page, BREWER_BUTTON);
      await goFromSignInToRegistration(page);
      const password = await register(page, email);

      await expectRegistrationPage(page, BREWER_PAGE);
      expect(await getBirraPointRoles(email)).toEqual(['BREWER']);

      await signedOut(browser, async (again) => {
        await goToLogin(again);
        await submitKeycloakLogin(again, email, password);
        await expect(again).toHaveURL(/\/brewer\/entries$/);
        await expect(again.getByRole('heading', { level: 1, name: 'Mis cervezas' })).toBeVisible();
      });
    },
  );

  test('a judge account adds roles with the other buttons and keeps the ones it has', async ({
    page,
    browser,
  }) => {
    test.setTimeout(120_000);
    const email = newEmail('judge');

    await pressOnPublicPage(page, JUDGE_BUTTON);
    await goFromSignInToRegistration(page);
    const password = await register(page, email);
    await expectRegistrationPage(page, JUDGE_PAGE);
    expect(await getBirraPointRoles(email)).toEqual(['JUDGE']);

    // One role: straight to the judge's tables, without a choice.
    await signedOut(browser, async (again) => {
      await goToLogin(again);
      await submitKeycloakLogin(again, email, password);
      await expect(again).toHaveURL(/\/judge\/tables$/);
    });

    // Already signed in: no form, and under 3 seconds (SC-073). With an open session Keycloak
    // answers with a redirect; a page served by it would be a form. Main frame only: keycloak-js
    // loads Keycloak pages of its own in hidden iframes.
    const keycloakPages: string[] = [];
    page.on('response', (response) => {
      if (
        response.request().isNavigationRequest() &&
        response.url().startsWith(KEYCLOAK_ORIGIN) &&
        response.status() === 200 &&
        // Read last: frame() can throw for navigations that are not of interest here.
        response.frame() === page.mainFrame()
      ) {
        keycloakPages.push(response.url());
      }
    });
    await page.goto(`/concursos/${slug}`);
    const button = page.getByRole('button', { name: BREWER_BUTTON });
    await expect(button).toBeVisible();
    const pressedAt = Date.now();
    await button.click();
    await expectRegistrationPage(page, BREWER_PAGE);
    expect(Date.now() - pressedAt).toBeLessThan(3_000);
    expect(keycloakPages).toEqual([]);
    expect(await getBirraPointRoles(email)).toEqual(['BREWER', 'JUDGE']);

    // A role already held: same page, nothing changes.
    await pressOnPublicPage(page, JUDGE_BUTTON);
    await expectRegistrationPage(page, JUDGE_PAGE);
    expect(await getBirraPointRoles(email)).toEqual(['BREWER', 'JUDGE']);

    await signedOut(browser, async (again) => {
      await goToLogin(again);
      await submitKeycloakLogin(again, email, password);
      await expectPicker(again, ['Juez', 'Cervecero']);
      await again.getByRole('button', { name: 'Cervecero', exact: true }).click();
      await expect(again).toHaveURL(/\/brewer\/entries$/);
    });

    // Signed out with an existing account: the organizer button, then "sign in" from the form.
    await signedOut(browser, async (again) => {
      await again.goto('/');
      await again.getByRole('button', { name: ORGANIZER_BUTTON }).click();
      await expect(again.locator('#kc-register-form')).toBeVisible();
      await again.locator('a[href*="/login-actions/authenticate"]').click();
      await landOnDashboard(again, () => submitKeycloakLogin(again, email, password));
    });
    expect(await getBirraPointRoles(email)).toEqual(['BREWER', 'JUDGE', 'ORGANIZER']);

    await signedOut(browser, async (again) => {
      await goToLogin(again);
      await submitKeycloakLogin(again, email, password);
      await expectPicker(again, ['Organizador', 'Juez', 'Cervecero']);
    });
  });

  test('an account from the plain sign-in holds no role and can become an organizer', async ({
    page,
  }) => {
    const email = newEmail('plain');

    await goToLogin(page);
    await page.locator('a[href*="/login-actions/registration"]').click();
    await register(page, email);

    await expect(page.getByText('Tu cuenta todavía no tiene acceso')).toBeVisible();
    await expect(page.getByRole('link', { name: 'Ver concursos publicados' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Cerrar sesión' })).toBeVisible();
    expect(await getBirraPointRoles(email)).toEqual([]);

    // Effective without signing in again.
    await landOnDashboard(page, () =>
      page.getByRole('button', { name: 'Ser organizador' }).click(),
    );
    expect(await getBirraPointRoles(email)).toEqual(['ORGANIZER']);
  });

  test('a return link opened by hand grants nothing until it is confirmed', async ({ page }) => {
    const account = await createUserWithoutRole(newEmail('link'));
    const returnLink = `/auth/return?intent=judge&competition=${slug}`;
    const roleRequests = countRoleRequests(page);

    // Signed out, and then a link with a role that does not exist.
    await page.goto(returnLink);
    await expect(page.getByRole('button', { name: 'Iniciar sesión' })).toBeVisible();

    await goToLogin(page);
    await submitKeycloakLogin(page, account.email, account.password);
    await expect(page.getByText('Tu cuenta todavía no tiene acceso')).toBeVisible();

    await page.goto(`/auth/return?intent=admin&competition=${slug}`);
    await expect(page.getByText('Este enlace no es válido')).toBeVisible();

    await page.goto(returnLink);
    const confirm = page.getByRole('button', { name: 'Confirmar' });
    await expect(confirm).toBeVisible();
    // The page names the role.
    await expect(page.locator('body')).toContainText(/juez/i);
    expect(roleRequests()).toBe(0);
    expect(await getBirraPointRoles(account.email)).toEqual([]);

    await confirm.click();
    await expectRegistrationPage(page, JUDGE_PAGE);
    expect(await getBirraPointRoles(account.email)).toEqual(['JUDGE']);
  });

  test('a failed grant offers a retry and opens no workspace', async ({ page }) => {
    const account = await createUserWithoutRole(newEmail('retry'));
    await page.route(
      `${API_BASE_URL}/api/v1/me/roles`,
      (route) => route.abort('connectionfailed'),
      {
        times: 1,
      },
    );

    await pressOnPublicPage(page, JUDGE_BUTTON);
    await submitKeycloakLogin(page, account.email, account.password);

    await expect(page.getByRole('alert')).toBeVisible();
    await expect(page).toHaveURL(/\/auth\/return\?/);
    expect(await getBirraPointRoles(account.email)).toEqual([]);

    // Same tab, same path: the retry does not ask for confirmation.
    await page.getByRole('button', { name: 'Reintentar' }).click();
    await expectRegistrationPage(page, JUDGE_PAGE);
    expect(await getBirraPointRoles(account.email)).toEqual(['JUDGE']);
  });
});

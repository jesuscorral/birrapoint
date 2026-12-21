import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { KEYCLOAK_ORIGIN } from './env';

// The app's entry point stopped auto-redirecting to Keycloak: `/` now renders the welcome screen
// ("Entra en tu concurso") and the redirect happens on "Iniciar sesión". Every spec had its own
// `page.goto('/')` + `waitForURL(keycloak)` pair, so all of them hung on the welcome screen until
// the test timed out. That flow lives here now.
//
// This is long-standing — it came in with the FR-001 welcome redesign — but it blocks every
// spec, so nothing else in e2e/ can be verified without it.

/**
 * Fills and submits the Keycloak-hosted login form. Assumes the page is already on Keycloak.
 *
 * Selectors are scoped to #kc-form-login and structural rather than id-based, because the
 * birrapoint theme (infra/keycloak/themes/birrapoint) replaced the stock markup: its submit is a
 * plain `input[type=submit]` with no `#kc-login` id, and on the "restart login" path it renders a
 * second, hidden `#username`, which makes a bare `#username` locator ambiguous under strict mode.
 */
export async function submitKeycloakLogin(
  page: Page,
  username: string,
  password: string,
): Promise<void> {
  const form = page.locator('#kc-form-login');
  await form.locator('input[name="username"]:not([type="hidden"])').fill(username);
  await form.locator('input[name="password"]').fill(password);
  await form.locator('input[type="submit"]').click();
}

/** Welcome screen -> Keycloak. Leaves the page on the Keycloak login form. */
export async function goToLogin(page: Page): Promise<void> {
  await page.goto('/');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.waitForURL(new RegExp(`^${KEYCLOAK_ORIGIN}/`));
}

/** Full login, landing on the role's post-login route. */
export async function login(
  page: Page,
  username: string,
  password: string,
  landing: string,
): Promise<void> {
  await goToLogin(page);
  await submitKeycloakLogin(page, username, password);
  await page.waitForURL(landing);
}

/** Organizer login, landing on the dashboard. */
export async function loginAsOrganizer(
  page: Page,
  username = 'organizer',
  password = 'organizer',
): Promise<void> {
  await login(page, username, password, '**/organizer/dashboard');
}

/**
 * Judge login with a temporary credential: the forced password change, then the judge workspace.
 *
 * FR-002: an account holding both roles chooses its workspace on /select-role. App-provisioned
 * judges currently also hold ORGANIZER (realm default role), so the picker appears after the
 * password change and "Juez" is chosen here. Single-role accounts land on /judge/tables directly.
 * Takes the password explicitly: the one captured at provisioning time is replaced by the one
 * delivered in the invitation email. `onRolePicker` runs while the picker is shown (the a11y sweep
 * scans it there).
 */
export async function loginAsJudge(
  page: Page,
  email: string,
  password: string,
  onRolePicker?: (page: Page) => Promise<void>,
): Promise<void> {
  await goToLogin(page);
  await submitKeycloakLogin(page, email, password);

  await expect(page.locator('#password-new')).toBeVisible();
  const newPassword = `Judge-${crypto.randomUUID()}`;
  await page.locator('#password-new').fill(newPassword);
  await page.locator('#password-confirm').fill(newPassword);
  await page.locator('#kc-passwd-update-form input[type="submit"]').click();

  await page.waitForURL(/\/(judge\/tables|select-role)$/);
  if (new URL(page.url()).pathname === '/select-role') {
    await onRolePicker?.(page);
    await page.getByRole('button', { name: 'Juez', exact: true }).click();
  }
  await page.waitForURL('**/judge/tables');
}

import { test, expect } from '@playwright/test';
import {
  createJudgeUser,
  deleteUser,
  grantRealmRole,
  ProvisionedJudge,
} from './support/keycloak-admin';
import { goToLogin, submitKeycloakLogin } from './support/auth';
import { BASE_URL, KEYCLOAK_ORIGIN } from './support/env';

// quickstart.md scenario 1 / spec.md US1 (FR-001–FR-002). Asserts the TARGET nested landing URLs
// (/organizer/dashboard, /judge/tables) that the auth redesign introduces — today's app only has flat
// /organizer and /judge placeholder routes, so this spec is expected to fail until it lands.

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

// The welcome screen at the PWA origin root.
const WELCOME_URL = new RegExp(`^${BASE_URL.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}/$`);

test.describe('US1 — secure access with role-based entry', () => {
  let judge: ProvisionedJudge;

  test.beforeAll(async () => {
    judge = await createJudgeUser(`judge-${Date.now()}-${crypto.randomUUID()}@birrapoint.local`);
    await grantRealmRole(judge.id, 'JUDGE');
  });

  test.afterAll(async () => {
    // Guard against beforeAll having thrown before `judge` was assigned (e.g. Keycloak down) —
    // an unguarded `judge.id` here would mask the real failure with a TypeError in afterAll.
    if (judge?.id) {
      await deleteUser(judge.id);
    }
  });

  // `/` is the public welcome screen now (FR-001), so it no longer redirects on its own — the
  // hand-off happens on "Iniciar sesión". The PKCE parameters are what this test is really about,
  // and they are unchanged.
  test('login hands off to the Keycloak hosted form with PKCE', async ({ page }) => {
    await goToLogin(page);

    await page.waitForURL(
      new RegExp(`^${KEYCLOAK_ORIGIN}/realms/birrapoint/protocol/openid-connect/auth`),
    );

    const redirectUrl = new URL(page.url());
    expect(redirectUrl.searchParams.get('client_id')).toBe('birrapoint-spa');
    expect(redirectUrl.searchParams.get('code_challenge_method')).toBe('S256');
    expect(redirectUrl.searchParams.get('code_challenge')).toBeTruthy();
  });

  // The welcome screen being public must not mean the app is. keycloak.providers.ts uses
  // `onLoad: 'check-sso'`, which deliberately does not force authentication, so an anonymous deep
  // link falls through to the public welcome screen (see role.guard.ts) rather than bouncing to
  // Keycloak. What matters is that the guarded screen itself never renders.
  test('an unauthenticated deep link into a guarded route never renders it', async ({ page }) => {
    await page.goto('/organizer/dashboard');

    await expect(page).toHaveURL(WELCOME_URL);
    await expect(page.getByRole('heading', { name: 'Entra en tu concurso' })).toBeVisible();
    await expect(page.locator('app-organizer-dashboard')).not.toBeAttached();
  });

  test('organizer login lands on /organizer/dashboard', { tag: '@smoke' }, async ({ page }) => {
    await goToLogin(page);

    await submitKeycloakLogin(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);

    await page.waitForURL('**/organizer/dashboard');
    await expect(page).toHaveURL(/\/organizer\/dashboard$/);
  });

  test('judge login lands on /judge/tables', async ({ page }) => {
    await goToLogin(page);

    await submitKeycloakLogin(page, judge.email, judge.password);

    await page.waitForURL('**/judge/tables');
    await expect(page).toHaveURL(/\/judge\/tables$/);
  });
});

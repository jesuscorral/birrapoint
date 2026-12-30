import type { Page } from '@playwright/test';

export interface NewAccount {
  firstName: string;
  lastName: string;
  email: string;
}

/**
 * Creates an account through the registration form of Keycloak. Assumes the page is on its sign-in,
 * where the judge and brewer buttons lead. Returns the password.
 */
export async function registerFromSignIn(page: Page, account: NewAccount): Promise<string> {
  const password = `Signup-${crypto.randomUUID()}`;
  await page.locator('a[href*="/login-actions/registration"]').click();
  const form = page.locator('#kc-register-form');
  await form.locator('input[name="firstName"]').fill(account.firstName);
  await form.locator('input[name="lastName"]').fill(account.lastName);
  await form.locator('input[name="email"]').fill(account.email);
  await form.locator('input[name="password"]').fill(password);
  await form.locator('input[name="password-confirm"]').fill(password);
  await form.locator('input[name="acceptTerms"]').check();
  await form.locator('input[type="submit"]').click();
  return password;
}

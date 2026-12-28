import AxeBuilder from '@axe-core/playwright';
import { test, expect, Page } from '@playwright/test';
import { loginAsOrganizer } from './support/auth';
import { API_BASE_URL, BASE_URL } from './support/env';
import { createOrganizerUser, deleteUser } from './support/keycloak-admin';
import type { ProvisionedOrganizer } from './support/keycloak-admin';

// quickstart.md scenario 65 (US65-US67): an organizer connects a Stripe account. The API runs with
// the simulated provider (e2e:stack selects it); the page of Stripe is replaced in the browser.

const STATUS_URL = '**/api/v1/me/organizer/stripe';

async function expectNoA11yViolations(page: Page, label: string): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, `${label}: ${JSON.stringify(results.violations, null, 2)}`).toEqual(
    [],
  );
}

test.describe('US65: Stripe account of the organizer', () => {
  let organizer: ProvisionedOrganizer;

  test.beforeEach(async () => {
    // An account of its own: once connected, an organizer stays connected.
    organizer = await createOrganizerUser(`e2e-stripe-${crypto.randomUUID()}@example.test`);
  });

  test.afterEach(async () => {
    await deleteUser(organizer.id);
  });

  test('connects an account and sees that it can charge on returning', async ({ page }) => {
    await page.route('https://payments.simulated.invalid/**', (route) =>
      route.fulfill({
        contentType: 'text/html',
        body: `<h1>Stripe</h1><a href="${BASE_URL}/organizer/payments?stripe=return">Finish</a>`,
      }),
    );
    await loginAsOrganizer(page, organizer.email, organizer.password);
    await page.getByRole('link', { name: 'Cobros', exact: true }).click();

    const state = page.locator('.state');
    await expect(state).toContainText('Sin conectar');
    await expect(page.getByText('Solo se admiten cuentas de España')).toBeVisible();
    await expectNoA11yViolations(page, 'not connected');

    await page.getByRole('button', { name: 'Conectar con Stripe' }).click();
    await page.waitForURL('https://payments.simulated.invalid/**');
    await page.getByRole('link', { name: 'Finish' }).click();

    await expect(state).toContainText('Lista para cobrar');
    await expect(page).toHaveURL(`${BASE_URL}/organizer/payments`);
    await expectNoA11yViolations(page, 'ready');

    await page.goto('/organizer/payments?stripe=expired');
    await expect(page.getByRole('alert')).toContainText('ha caducado');
    await expect(state).toContainText('Lista para cobrar');
  });

  test('every other state of the page is accessible', async ({ page }) => {
    await loginAsOrganizer(page, organizer.email, organizer.password);
    const states = [
      { name: 'Incompleta', detailsSubmitted: false },
      { name: 'En revisión', detailsSubmitted: true },
    ];
    for (const { name, detailsSubmitted } of states) {
      await page.route(STATUS_URL, (route) =>
        route.fulfill({ json: { connected: true, detailsSubmitted, chargesEnabled: false } }),
      );
      await page.goto('/organizer/payments');
      await expect(page.locator('.state')).toContainText(name);
      await expect(page.getByRole('button', { name: 'Continuar en Stripe' })).toBeVisible();
      await expectNoA11yViolations(page, name);
      await page.unroute(STATUS_URL);
    }

    await page.route(STATUS_URL, (route) => route.fulfill({ status: 500 }));
    await page.goto('/organizer/payments');
    await expect(page.getByRole('alert')).toContainText('No se ha podido cargar');
    await expect(page.locator('.state')).toHaveCount(0);
    await expectNoA11yViolations(page, 'error');
    await page.unroute(STATUS_URL);
    await page.getByRole('button', { name: 'Reintentar' }).click();
    await expect(page.locator('.state')).toContainText('Sin conectar');
  });

  test('a forged notification is refused', async ({ request }) => {
    const response = await request.post(`${API_BASE_URL}/api/v1/webhooks/stripe`, {
      headers: { 'Stripe-Signature': `t=${Math.floor(Date.now() / 1000)},v1=${'0'.repeat(64)}` },
      data: { id: 'evt_forged', type: 'account.updated' },
    });

    expect(response.status()).toBe(400);
    expect(await response.json()).toMatchObject({
      type: 'urn:birrapoint:invalid-webhook-signature',
    });
  });
});

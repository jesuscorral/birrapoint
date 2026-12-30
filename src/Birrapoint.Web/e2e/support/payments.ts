import { expect } from '@playwright/test';
import type { APIRequestContext, Page } from '@playwright/test';
import { API_BASE_URL, BASE_URL } from './env';

// The API of the E2E stack runs with the simulated payment provider: its pages do not exist, and
// it hands over the notification that Stripe would send.

export const PAYMENT_PAGES = 'https://payments.simulated.invalid';

/** Every page of Stripe is replaced by one with a "Back" link to that path of the app. */
export async function replaceStripe(page: Page, link: () => string): Promise<void> {
  await page.route(`${PAYMENT_PAGES}/**`, (route) =>
    route.fulfill({
      contentType: 'text/html',
      body: `<h1>Stripe</h1><a href="${BASE_URL}${link()}">Back</a>`,
    }),
  );
}

/** Pays the page and delivers its notification to the webhook. */
export async function pay(request: APIRequestContext, checkoutUrl: string): Promise<void> {
  const checkoutId = new URL(checkoutUrl).pathname.split('/').pop()!;
  const simulated = await request.post(
    `${API_BASE_URL}/api/v1/simulated-payments/${checkoutId}/paid`,
  );
  expect(simulated.status()).toBe(200);
  const { payload, signature } = await simulated.json();
  const delivered = await request.post(`${API_BASE_URL}/api/v1/webhooks/stripe`, {
    headers: { 'Stripe-Signature': signature, 'Content-Type': 'application/json' },
    data: Buffer.from(payload, 'utf8'),
  });
  expect(delivered.status()).toBe(200);
}

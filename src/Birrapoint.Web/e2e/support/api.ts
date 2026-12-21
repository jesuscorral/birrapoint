import type { Page } from '@playwright/test';
import { API_BASE_URL } from './env';

/**
 * Returns the `Authorization` header value of the next authenticated API request that
 * `triggerRequest` causes. This is how the suite calls backend endpoints that have no UI (the
 * evaluation correction, late-sync and out-of-scope `404` checks) as the signed-in user. Captured
 * at the point of use so the token cannot be stale.
 */
export async function captureBearerToken(
  page: Page,
  triggerRequest: () => Promise<unknown>,
): Promise<string> {
  const [request] = await Promise.all([
    page.waitForRequest(
      (req) => req.url().startsWith(API_BASE_URL) && !!req.headers()['authorization'],
    ),
    triggerRequest(),
  ]);
  const header = request.headers()['authorization'];
  if (!header) {
    throw new Error('Could not capture a bearer token from an authenticated API request.');
  }
  return header;
}

import { defineConfig, devices } from '@playwright/test';
import { BASE_URL } from './support/env';

/**
 * E2E suites for BirraPoint (quickstart.md scenarios). The a11y/ folder holds the
 * axe-core WCAG 2.1 AA checks that gate every judge-facing route (SC-009).
 *
 * The suite needs the whole Aspire stack (PWA, API, Keycloak, Mailpit) already running. From
 * src/Birrapoint.Web/ use `npm run e2e:stack` (starts the stack if needed, runs, stops what it
 * started) or `npm run e2e:smoke` for the @smoke subset; plain `npm run e2e` only runs the tests
 * against a stack you started yourself.
 */
const isCi = !!process.env['CI'];

export default defineConfig({
  testDir: '.',
  fullyParallel: true,
  // One local stack serves every worker; more than two starve it and trip the expect timeouts. CI sets its own count.
  workers: isCi ? undefined : 2,
  forbidOnly: isCi,
  failOnFlakyTests: isCi,
  retries: isCi ? 1 : 0,
  reporter: isCi
    ? [['list'], ['html', { open: 'never' }], ['junit', { outputFile: 'test-results/junit.xml' }]]
    : 'list',
  use: {
    baseURL: BASE_URL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});

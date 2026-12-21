import path from 'node:path';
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

// Every output sits under e2e/ whatever the working directory, where the CI failure artifact collects it (e2e.yml).
// Playwright empties outputDir at the start of a run, so the artifacts get a folder of their own and junit.xml stays out of it.
const resultsDir = path.join(__dirname, 'test-results');

export default defineConfig({
  testDir: '.',
  outputDir: path.join(resultsDir, 'artifacts'),
  fullyParallel: true,
  // One local stack serves every worker; more than two starve it and trip the expect timeouts. CI sets its own count.
  workers: isCi ? undefined : 2,
  forbidOnly: isCi,
  failOnFlakyTests: isCi,
  retries: isCi ? 1 : 0,
  reporter: isCi
    ? [
        ['list'],
        ['html', { open: 'never', outputFolder: path.join(__dirname, 'playwright-report') }],
        ['junit', { outputFile: path.join(resultsDir, 'junit.xml') }],
      ]
    : 'list',
  use: {
    baseURL: BASE_URL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});

import { test, expect } from '@playwright/test';
import { loginAsOrganizer } from './support/auth';
import { API_BASE_URL } from './support/env';
import { captureBearerToken } from './support/api';
import { createOrganizerUser, deleteUser, ProvisionedOrganizer } from './support/keycloak-admin';
import { createCompetition } from './support/organizer-wizard';

// Backfill for FR-050 (an organizer only sees and manages their own competitions) and the
// out-of-scope rule of rest-api.md: a resource outside the caller's scope answers 404, never
// revealing that it exists. Two real organizers, one competition owned by the first.

const ORGANIZER_A_USERNAME = 'organizer';
const ORGANIZER_A_PASSWORD = 'organizer';

test.describe('US13 — organizer isolation (FR-050)', () => {
  let organizerB: ProvisionedOrganizer;

  test.beforeAll(async () => {
    organizerB = await createOrganizerUser(
      `isolation-b-${Date.now()}-${crypto.randomUUID()}@birrapoint.local`,
    );
  });

  test.afterAll(async () => {
    if (organizerB?.id) {
      await deleteUser(organizerB.id);
    }
  });

  test(
    "another organizer neither sees nor reaches an organizer's competition",
    { tag: '@smoke' },
    async ({ page, browser }) => {
      // Two organizers, two sign-ins and a competition draft exceed the 30 s default on a cold stack.
      test.setTimeout(90_000);
      const competitionNameA = `E2E Isolation A ${Date.now()}-${crypto.randomUUID()}`;
      const competitionNameB = `E2E Isolation B ${Date.now()}-${crypto.randomUUID()}`;

      // Organizer A creates a competition.
      await loginAsOrganizer(page, ORGANIZER_A_USERNAME, ORGANIZER_A_PASSWORD);
      const competitionIdA = await createCompetition(page, competitionNameA);

      const contextB = await browser.newContext();
      const pageB = await contextB.newPage();
      try {
        await loginAsOrganizer(pageB, organizerB.email, organizerB.password);

        // B's own competition makes the dashboard list render, so the absence of A's is a real
        // observation and not an empty page.
        await createCompetition(pageB, competitionNameB);
        await pageB.goto('/organizer/dashboard');
        await expect(
          pageB.locator('a.competition-list-item').filter({ hasText: competitionNameB }),
        ).toBeVisible();
        await expect(pageB.getByText(competitionNameA)).toHaveCount(0);

        // B opens A's competition by URL: the API answers 404 and A's data never renders.
        const [openResponse] = await Promise.all([
          pageB.waitForResponse(
            (response) =>
              response.request().method() === 'GET' &&
              new URL(response.url()).pathname === `/api/v1/competitions/${competitionIdA}`,
          ),
          pageB.goto(`/organizer/competitions/${competitionIdA}`),
        ]);
        expect(openResponse.status()).toBe(403);
        await expect(pageB.getByText(competitionNameA)).toHaveCount(0);
        await expect(pageB.getByText('No hemos podido cargar esta competición.')).toBeVisible();
        await expect(pageB.getByLabel('Nombre de la competición')).toHaveCount(0);

        // The same read with B's own token, outside the UI.
        const tokenB = await captureBearerToken(pageB, () => pageB.reload());
        const apiResponse = await pageB.request.get(
          `${API_BASE_URL}/api/v1/competitions/${competitionIdA}`,
          { headers: { Authorization: tokenB } },
        );
        expect(apiResponse.status()).toBe(404);
      } finally {
        await contextB.close();
      }
    },
  );
});

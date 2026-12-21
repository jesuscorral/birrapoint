import { test, expect, Page } from '@playwright/test';
import { submitKeycloakLogin } from './support/auth';
import { keycloakUserExists } from './support/keycloak-admin';
import { KEYCLOAK_ORIGIN } from './support/env';
import { expectNoNewMailpitMessageTo, waitForMailpitMessageTo } from './support/mailpit';

// quickstart.md scenario 4 / spec.md US4 (FR-014/FR-015/FR-059): bulk-add judge emails incl. one
// duplicate -> profiles created (no invitation yet), duplicate reported; triggering the separate,
// explicit "Notify judges" action (FR-059, shared with User Story 14's spreadsheet import) then
// delivers the invitation, visible in Mailpit (:8025). Registration no longer sends an invitation
// automatically (Session 2026-08-02 — supersedes the originally-automatic dispatch).

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

// The birrapoint custom Keycloak theme (infra/keycloak/themes/birrapoint/login/login.ftl) renders
// the submit control as a bare `<input type="submit">` with no id — `#kc-login` (the default
// Keycloak theme's id, which every other spec in this suite still targets) does not exist here.
// FR-001 (Session 2026-08-02): '/' now renders a public welcome page instead of redirecting
// straight to Keycloak — reach the hosted login via the "Iniciar sesión" action and skip the
// handoff screen's 1.5s auto-redirect by clicking through it directly.
async function signIn(page: Page, username: string, password: string): Promise<void> {
  await page.goto('/');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.waitForURL('**/auth/handoff');
  await page.getByRole('button', { name: /Continuar/ }).click();
  await page.waitForURL(new RegExp(`^${KEYCLOAK_ORIGIN}/`));
  await submitKeycloakLogin(page, username, password);
}

function uniqueCompetitionName(): string {
  return `E2E Judges Comp ${Date.now()}-${crypto.randomUUID()}`;
}

function uniqueJudgeEmail(label: string): string {
  return `e2e-judge-${label}-${Date.now()}-${crypto.randomUUID()}@brew.example`;
}

// Creates a competition via the wizard's Basics step (the judges route needs a real, persisted
// competitionId) and returns its id, without going through the rest of the wizard. Spanish
// labels/button per the wizard redesign already on this branch (commit 47a77f4). Navigates via the
// dashboard's own "New competition" link (in-app RouterLink) rather than page.goto() — a full
// page.goto() to a deep authenticated route forces a reload that re-triggers the Keycloak OAuth
// redirect dance, which this app does not currently settle from within a reasonable time.
async function createCompetition(page: Page): Promise<string> {
  await page.getByRole('link', { name: 'New competition' }).click();

  // bp-input (shared/components/bp-input) reflects its static `id` attribute onto both its host
  // element and the inner native <input>, producing a duplicate DOM id — <label for> resolves to
  // the wrong (host) element as a result, so getByLabel() cannot find these fields. Targeting the
  // native <input> tag directly sidesteps that for functional interaction.
  await page.locator('input#basics-name').fill(uniqueCompetitionName());
  await page.locator('input#basics-venue').fill('Salón de Actos, Madrid');
  await page.locator('input#basics-start').fill('2026-09-01');
  await page.locator('input#basics-end').fill('2026-09-03');

  // The wizard's forward action is "Siguiente" on every step now.
  await page.getByRole('button', { name: 'Siguiente' }).click();
  await page.waitForURL(/\/organizer\/competitions\/[0-9a-fA-F-]{36}(\?step=\d)?$/);

  return new URL(page.url()).pathname.split('/').pop()!;
}

test.describe('US4 — judge registration with deferred, explicit invitation notification', () => {
  test.beforeEach(async ({ page }) => {
    await signIn(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);
    await page.waitForURL('**/organizer/dashboard');
  });

  test('bulk-add emails incl. one duplicate reports created/skipped and delivers an invitation visible in Mailpit', async ({
    page,
  }) => {
    const competitionId = await createCompetition(page);

    await page.goto(`/organizer/competitions/${competitionId}/judges`);
    await expect(page.getByRole('heading', { name: 'Judge management' })).toBeVisible();

    const emailA = uniqueJudgeEmail('a');
    const emailB = uniqueJudgeEmail('b');
    const emailC = uniqueJudgeEmail('c');
    const duplicateEmail = emailB; // repeated in the pasted list -> duplicate-in-list

    const emailsInput = [emailA, emailB, emailC, duplicateEmail].join('\n');

    await page.getByLabel('Judge emails (one per line, or comma-separated)').fill(emailsInput);
    await page.getByRole('button', { name: 'Register judges' }).click();

    // Registration report is a plain <div aria-label="..."> (no implicit landmark role), so an
    // attribute selector is used rather than getByRole('region', ...) / getByLabel (both of which
    // target elements with a nameable ARIA role, which a bare div lacks).
    const report = page.locator('div[aria-label="Registration report"]');
    await expect(report).toBeVisible();

    // 3 unique emails created, the repeated occurrence of emailB skipped as duplicate-in-list.
    for (const email of [emailA, emailB, emailC]) {
      await expect(report.getByText(email, { exact: true })).toBeVisible();
    }
    await expect(
      report.getByText(`${duplicateEmail} — duplicate in the pasted list`),
    ).toBeVisible();

    // Delivery status table lists all three created judges, still Pending — RegisterJudges only
    // provisions the Keycloak account (ProvisionJudgeAccount), it no longer enqueues the
    // invitation send (FR-014/Session 2026-08-02).
    const deliveryStatus = page.getByRole('region', { name: 'Delivery status' });
    for (const email of [emailA, emailB, emailC]) {
      const row = deliveryStatus.locator(`tr[data-judge-email="${email}"]`);
      await expect(row).toBeVisible();
      await expect(row).toContainText('Pending');
    }

    // No invitation has been sent yet for any of them. Wait until the account exists first: it is
    // created by the background provisioning (FR-014), the step that would precede any send.
    await expect
      .poll(() => keycloakUserExists(emailA), {
        message: `Keycloak user ${emailA} not provisioned`,
      })
      .toBe(true);
    await expectNoNewMailpitMessageTo(
      page.request,
      emailA,
      'expected no Mailpit message before "Notificar jueces" (RegisterJudges never sends an invitation, R-20/FR-059)',
    );

    // Registering the same email again (a second call) now hits the already-registered path.
    await page.getByLabel('Judge emails (one per line, or comma-separated)').fill(emailA);
    await page.getByRole('button', { name: 'Register judges' }).click();

    await expect(report.getByText(`${emailA} — already registered`)).toBeVisible();

    // FR-059: the separate, explicit "Notify judges" action is what actually delivers the
    // invitation — covering judges from both provisioning paths (this plain email-list flow and
    // User Story 14's spreadsheet import).
    // The action asks for confirmation through window.confirm; unhandled, Playwright dismisses it.
    page.once('dialog', (dialog) => void dialog.accept());
    await deliveryStatus.getByRole('button', { name: /^Notificar \d+ jueces$/ }).click();
    await expect(deliveryStatus.getByText('Se enviarán 3 invitaciones en breve.')).toBeVisible();

    // Invitation delivery is asynchronous (DispatchJob) -- verify it actually landed in Mailpit.
    const message = await waitForMailpitMessageTo(page.request, emailA);
    expect(message.Subject).toContain('invited to judge');

    // The delivery status table reflects the now-Sent invitation once reloaded post-notify.
    await expect(async () => {
      await page.reload();
      await expect(
        page
          .getByRole('region', { name: 'Delivery status' })
          .locator(`tr[data-judge-email="${emailA}"]`),
      ).toContainText('Sent');
    }).toPass({ timeout: 10_000 });
  });
});

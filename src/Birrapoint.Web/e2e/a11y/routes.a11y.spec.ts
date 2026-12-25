import path from 'node:path';
import { test, expect, Browser, Page, Locator } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';
import {
  createJudgeUser,
  createUserWithoutRole,
  deleteUser,
  grantRealmRole,
  ProvisionedJudge,
} from '../support/keycloak-admin';
import { goToLogin, submitKeycloakLogin, loginAsJudge } from '../support/auth';
import { waitForMailpitMessageTo, fetchMailpitMessageDetail } from '../support/mailpit';
import {
  blindCodesByStyle,
  createCompetition,
  defineCategory,
  goToWizardStep,
  WIZARD_STEPS,
  notifyJudges,
  setRegistrationWindow,
} from '../support/organizer-wizard';
import { addTable, dropBeerOnTable, pointerDrag } from '../support/board';

// SC-009: WCAG 2.1 AA sweep (Constitution Principle VIII) across every public, organizer and
// judge-facing route in src/app/app.routes.ts. One continuous, realistic journey — reusing the
// exact login/setup helpers other US* specs already use — rather than 12 independent tests each
// re-paying full Keycloak+import+table setup, since axe-core's own check is cheap relative to
// that setup cost. Every `test.step` below scans exactly once per distinct route:
//   /organizer/dashboard, /organizer/competitions/new, /organizer/competitions/:id,
//   /organizer/competitions/:id/import, /organizer/competitions/:id/judges,
//   /organizer/competitions/:id/tables, /organizer/competitions/:id/monitor,
//   /organizer/competitions/:id/dispatch, /concursos, /concursos/:slug, /judge/tables,
//   /judge/tables/:tableId,
//   /judge/tables/:tableId/samples/:beerEntryId, /judge/tables/:tableId/discrepancies,
//   / (account without a role), /auth/return (confirmation), /concursos/:slug/juez,
//   /concursos/:slug/cervezas, /brewer/entries.

const ORGANIZER_USERNAME = 'organizer';
const ORGANIZER_PASSWORD = 'organizer';

const FIXTURE_PATH = path.resolve(__dirname, '../fixtures/entries-with-errors.xlsx');

const SECTIONS = [
  { legend: 'Aroma', score: 10, comment: 'Citrus and pine hop aroma, moderate intensity.' },
  { legend: 'Apariencia', score: 2, comment: 'Deep golden, persistent white head, brilliant.' },
  { legend: 'Sabor', score: 15, comment: 'Balanced malt backbone with resinous hop finish.' },
  {
    legend: 'Sensación en boca',
    score: 4,
    comment: 'Medium body, lively carbonation, dry finish.',
  },
  {
    legend: 'Impresión general',
    score: 8,
    comment: 'A clean, well-executed example of the style.',
  },
] as const;

async function assertNoA11yViolations(page: Page, label: string): Promise<void> {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(results.violations, `${label}:\n${JSON.stringify(results.violations, null, 2)}`).toEqual(
    [],
  );
}

function uniqueCompetitionName(): string {
  return `E2E A11y Comp ${Date.now()}-${crypto.randomUUID()}`;
}

function uniqueJudgeEmailSuffix(): string {
  return `${Date.now()}-${crypto.randomUUID()}`;
}

// Mirrors us6/us7's readTemporaryPasswordFromInvitation.
async function readTemporaryPasswordFromInvitation(
  request: Page['request'],
  email: string,
): Promise<string> {
  const message = await waitForMailpitMessageTo(request, email);
  const detail = await fetchMailpitMessageDetail(request, message.ID);
  const match = /Your temporary password is: \*([^*]+)\*/.exec(detail.Text);
  if (!match) {
    throw new Error(`Could not find a temporary password in the invitation email to ${email}.`);
  }
  return match[1];
}

function mesaCard(page: Page, name: string): Locator {
  return page
    .locator('article.mesa-card')
    .filter({ has: page.getByRole('heading', { level: 3, name, exact: true }) });
}

function beerToken(scope: Page | Locator, blindCode: string): Locator {
  return scope.getByRole('button', { name: `Beer ${blindCode} — view details`, exact: true });
}

function judgeSeat(scope: Page | Locator, displayName: string): Locator {
  return scope.getByRole('button', { name: `Judge ${displayName} — view details`, exact: true });
}

function competitionRow(page: Page, name: string): Locator {
  return page.locator('li.competition-list-row').filter({ hasText: name });
}

async function advanceCompetitionState(
  page: Page,
  competitionName: string,
  actionLabel: string,
): Promise<void> {
  const row = competitionRow(page, competitionName);
  await row.getByRole('button', { name: actionLabel, exact: true }).click();

  const dialog = page.getByRole('alertdialog', { name: 'Confirm advance competition state' });
  await expect(dialog).toBeVisible();
  await dialog.getByRole('button', { name: 'Confirm', exact: true }).click();
  await expect(dialog).not.toBeVisible();
}

function sectionFieldset(page: Page, legend: string): Locator {
  return page
    .locator('fieldset.evaluation-section')
    .filter({ has: page.locator('legend', { hasText: legend }) });
}

// Session 2026-09-21: the sheet is no longer a gated linear wizard — each section is reached by
// clicking its own name in the free-navigation nav bar, in any order, then Resumen to reach the
// submit action (mirrors judge behaviour after the redesign).
async function fillEvaluationForm(page: Page): Promise<void> {
  for (const section of SECTIONS) {
    await page.getByRole('button', { name: section.legend }).click();
    const fieldset = sectionFieldset(page, section.legend);
    await fieldset.getByLabel('Puntuación').fill(String(section.score));
    await fieldset.getByLabel('Comentario').fill(section.comment);
  }
  await page.getByRole('button', { name: 'Resumen' }).click();
}

async function submitEvaluationForNextSample(judgePage: Page): Promise<void> {
  const evaluateLink = judgePage.locator('a.evaluate-action');
  await expect(evaluateLink).toHaveCount(1);
  await evaluateLink.click();

  await judgePage.waitForURL(/\/judge\/tables\/[0-9a-fA-F-]+\/samples\/[0-9a-fA-F-]+$/);
  await fillEvaluationForm(judgePage);

  const [submitResponse] = await Promise.all([
    judgePage.waitForResponse(
      (response) =>
        response.request().method() === 'POST' &&
        /\/api\/v1\/me\/tables\/.+\/evaluations$/.test(new URL(response.url()).pathname),
    ),
    judgePage.getByRole('button', { name: 'Enviar evaluación' }).click(),
  ]);
  expect(submitResponse.status()).toBe(201);
}

// The pages of the sign-up paths, walked with one account that starts without any role: the adapted
// welcome page, the confirmation of a return link opened by hand, both registration pages and the
// brewer's entries.
async function scanSignUpPages(browser: Browser, slug: string): Promise<void> {
  const account = await createUserWithoutRole(
    `a11y-signup-${uniqueJudgeEmailSuffix()}@birrapoint.local`,
  );
  const context = await browser.newContext();
  const page = await context.newPage();
  const scan = (label: string): Promise<void> =>
    test.step(label, () => assertNoA11yViolations(page, label));

  const confirmReturnLink = async (intent: 'judge' | 'brewer'): Promise<void> => {
    await page.goto(`/auth/return?intent=${intent}&competition=${slug}`);
    await expect(page.getByRole('button', { name: 'Confirmar' })).toBeVisible();
    await scan(`/auth/return (confirmation, ${intent})`);
    await page.getByRole('button', { name: 'Confirmar' }).click();
  };

  try {
    await goToLogin(page);
    await submitKeycloakLogin(page, account.email, account.password);
    await expect(page.getByText('Tu cuenta todavía no tiene acceso')).toBeVisible();
    await scan('/ (account without a role)');

    await confirmReturnLink('brewer');
    await expect(
      page.getByRole('heading', { level: 1, name: 'Inscripción de cervezas' }),
    ).toBeVisible();
    await expect(page.getByRole('button', { name: 'Enviar inscripción' })).toBeVisible();
    await scan('/concursos/:slug/cervezas');

    await page.goto('/brewer/entries');
    await expect(page.getByRole('heading', { level: 1, name: 'Mis cervezas' })).toBeVisible();
    await scan('/brewer/entries');

    await confirmReturnLink('judge');
    await expect(
      page.getByRole('heading', { level: 1, name: 'Inscripción como juez' }),
    ).toBeVisible();
    await expect(page.getByRole('button', { name: 'Enviar solicitud' })).toBeVisible();
    await scan('/concursos/:slug/juez');

    await page.goto('/judge/applications');
    await expect(page.getByRole('heading', { level: 1, name: 'Mis solicitudes' })).toBeVisible();
    await expect(page.getByText('Todavía no has enviado ninguna solicitud.')).toBeVisible();
    await scan('/judge/applications');
  } finally {
    await context.close();
    await deleteUser(account.id);
  }
}

test.describe('WCAG 2.1 AA sweep — every organizer and judge route', () => {
  let judgeA: ProvisionedJudge;
  let judgeB: ProvisionedJudge;

  test.beforeAll(async () => {
    // Provisioned purely to get the JUDGE realm role assigned before the organizer's own
    // "Register judges" flow runs against these emails — see us6/us7's identical note
    // (Features/Judges/SendInvitationHandler never assigns a realm role to a freshly-created
    // Keycloak user).
    const suffix = uniqueJudgeEmailSuffix();
    judgeA = await createJudgeUser(`a11y-judge-a-${suffix}@birrapoint.local`);
    judgeB = await createJudgeUser(`a11y-judge-b-${suffix}@birrapoint.local`);
    // A second role for the judge who signs in, so the sweep reaches /select-role.
    await grantRealmRole(judgeA.id, 'ORGANIZER');
  });

  test.afterAll(async () => {
    if (judgeA?.id) {
      await deleteUser(judgeA.id);
    }
    if (judgeB?.id) {
      await deleteUser(judgeB.id);
    }
  });

  // One continuous journey shared by both tests below. 'judge' scans only the judge-facing routes
  // (the smoke gate); 'full' also scans every organizer route, /select-role and /dispatch.
  async function journey(page: Page, browser: Browser, mode: 'judge' | 'full'): Promise<void> {
    const scanOrganizer = async (label: string): Promise<void> => {
      if (mode === 'full') {
        await test.step(label, async () => {
          await assertNoA11yViolations(page, label);
        });
      }
    };

    // --- /organizer/dashboard ---
    await goToLogin(page);
    await submitKeycloakLogin(page, ORGANIZER_USERNAME, ORGANIZER_PASSWORD);
    await page.waitForURL('**/organizer/dashboard');
    await scanOrganizer('/organizer/dashboard');

    // --- /organizer/competitions/new (empty Basics step) ---
    await page.goto('/organizer/competitions/new');
    await expect(page.getByLabel('Nombre de la competición')).toBeVisible();
    await scanOrganizer('/organizer/competitions/new');

    const competitionName = uniqueCompetitionName();
    const competitionId = await createCompetition(page, competitionName);

    // --- /organizer/competitions/:id (Details step, reopened wizard) ---
    await expect(page.getByRole('button', { name: 'Guardar borrador' })).toBeVisible();
    await scanOrganizer('/organizer/competitions/:id');

    // --- wizard step 3 (Estilos) ---
    await goToWizardStep(page, competitionId, WIZARD_STEPS.styles);
    await expect(page.getByRole('region', { name: 'Catálogo de estilos BJCP' })).toBeVisible();
    await scanOrganizer('wizard step 3 (Estilos)');

    // The import step needs a category owning the fixture's styles before any row can be Valid.
    await defineCategory(page, competitionId, 'Estilos clásicos', ['21A', '20C']);

    // --- wizard step 4 (Importar cervezas), empty ---
    await expect(page.getByLabel('Archivo de inscripciones (.xlsx)')).toBeVisible();
    await scanOrganizer('wizard step 4 (empty)');

    await page.getByLabel('Archivo de inscripciones (.xlsx)').setInputFiles(FIXTURE_PATH);
    await page.getByRole('button', { name: 'Subir archivo' }).click();

    const rows = page.getByRole('region', { name: 'Filas importadas' });
    await expect(rows).toBeVisible({ timeout: 60_000 });
    const row = (n: number) => rows.locator('.import-row').nth(n - 1);
    await expect(row(3)).toContainText('Estilo no reconocido');
    await expect(row(4)).toContainText('Incompleta');
    await scanOrganizer('wizard step 4 (results, correction UI)');

    // The row editor is its own a11y surface (the catalog picker lives inside it now).
    await page.getByRole('button', { name: 'Editar fila #3' }).click();
    const editor = page.locator('.import-row__editor');
    await scanOrganizer('wizard step 4 (row editor)');
    await editor.getByLabel('Filter styles').fill('American IPA');
    await editor.locator('app-style-picker select').selectOption('21A');
    await editor.getByRole('button', { name: 'Assign style' }).click();
    await page.getByRole('button', { name: 'Guardar fila' }).click();
    await expect(row(3)).toContainText('Válida');

    await page.getByRole('button', { name: 'Excluir fila #4' }).click();
    await expect(row(4)).toContainText('Excluida');

    const consolidateButton = page.getByRole('button', { name: 'Consolidar' });
    await expect(consolidateButton).toBeEnabled();
    await consolidateButton.click();
    await expect(page.getByText('Importación consolidada')).toBeVisible();
    await scanOrganizer('wizard step 4 (consolidated)');

    const byStyle = await blindCodesByStyle(page, competitionId);
    const [beerBlindCodeA, beerBlindCodeB] = [...byStyle.values()].flat();

    // --- /organizer/competitions/:id/judges ---
    await page.goto(`/organizer/competitions/${competitionId}/judges`);
    await expect(page.getByRole('heading', { name: 'Judge management' })).toBeVisible();
    await scanOrganizer('/organizer/competitions/:id/judges (empty)');

    await page
      .getByLabel('Judge emails (one per line, or comma-separated)')
      .fill([judgeA.email, judgeB.email].join('\n'));
    await page.getByRole('button', { name: 'Register judges' }).click();

    const report = page.locator('div[aria-label="Registration report"]');
    await expect(report).toBeVisible();
    await expect(report.getByText(judgeA.email, { exact: true })).toBeVisible();
    await scanOrganizer('/organizer/competitions/:id/judges (registration report)');

    // FR-059/R-20: sending invitations is a separate, explicit action from registering judges —
    // "Register judges" only creates the Judge/Invitation rows (Pending). Nothing enqueues the
    // SendInvitation dispatch job, so no mail reaches Mailpit, until this is clicked. onNotify()
    // gates on a native window.confirm(); unhandled, Playwright auto-dismisses it, the click
    // silently no-ops on the early return, and nothing ever calls the API — hence the explicit
    // accept here rather than relying on the default.
    await notifyJudges(page);

    const judgeATempPassword = await readTemporaryPasswordFromInvitation(
      page.request,
      judgeA.email,
    );

    // --- /organizer/competitions/:id/tables ---
    await page.goto(`/organizer/competitions/${competitionId}/tables`);
    await expect(page.getByRole('heading', { name: 'Table management' })).toBeVisible();
    await scanOrganizer('/organizer/competitions/:id/tables (empty)');

    await addTable(page, 'Mesa 1');
    const mesa1 = mesaCard(page, 'Mesa 1');
    await expect(mesa1).toBeVisible();
    const mesa1Id = await mesa1.getAttribute('data-table-id');
    if (!mesa1Id) {
      throw new Error('Table id missing from data-table-id attribute.');
    }
    const mesa1Beers = page.locator(`#beers-${mesa1Id}`);
    const mesa1Judges = page.locator(`#judges-${mesa1Id}`);

    await dropBeerOnTable(page, beerBlindCodeA, mesa1Beers);
    await expect(beerToken(mesa1Beers, beerBlindCodeA)).toBeVisible();
    await dropBeerOnTable(page, beerBlindCodeB, mesa1Beers);
    await expect(beerToken(mesa1Beers, beerBlindCodeB)).toBeVisible();

    const judgeADisplayName = judgeA.email.slice(0, judgeA.email.indexOf('@'));
    await pointerDrag(page, judgeSeat(page, judgeADisplayName), mesa1Judges);
    await expect(judgeSeat(mesa1Judges, judgeADisplayName)).toBeVisible();

    await scanOrganizer('/organizer/competitions/:id/tables (assigned)');

    // --- Draft -> Active -> InEvaluation, via the real dashboard advance-state control ---
    // An open window, so the public detail is scanned with its registration actions.
    await setRegistrationWindow(page, competitionId, '2026-01-01', '2099-12-31');
    await page.goto('/organizer/dashboard');
    await advanceCompetitionState(page, competitionName, 'Publicar');
    await expect(competitionRow(page, competitionName).locator('.badge')).toHaveText('Active');

    // --- /concursos and /concursos/:slug, signed out ---
    if (mode === 'full') {
      const visitorContext = await browser.newContext();
      const visitorPage = await visitorContext.newPage();
      try {
        await visitorPage.goto('/concursos');
        const competitionLink = visitorPage.getByRole('link', { name: competitionName });
        await expect(competitionLink).toBeVisible();
        await test.step('/concursos', async () => {
          await assertNoA11yViolations(visitorPage, '/concursos');
        });

        await competitionLink.click();
        await visitorPage.waitForURL(/\/concursos\/[^/]+$/);
        await expect(visitorPage.getByRole('heading', { name: competitionName })).toBeVisible();
        await test.step('/concursos/:slug', async () => {
          await assertNoA11yViolations(visitorPage, '/concursos/:slug');
        });

        const slug = new URL(visitorPage.url()).pathname.split('/').pop()!;
        await scanSignUpPages(browser, slug);
      } finally {
        await visitorContext.close();
      }
    }

    await advanceCompetitionState(page, competitionName, 'Start evaluation');
    await expect(competitionRow(page, competitionName).locator('.badge')).toHaveText(
      'InEvaluation',
    );

    // --- /organizer/competitions/:id/monitor ---
    await competitionRow(page, competitionName).locator('a.competition-list-item').click();
    await page.waitForURL(new RegExp(`/organizer/competitions/${competitionId}/monitor$`));
    const tableRow = page.locator(`li.table-progress-row[data-table-id="${mesa1Id}"]`);
    await expect(tableRow).toBeVisible();
    await scanOrganizer('/organizer/competitions/:id/monitor');

    // --- Judge session: independent browser context/session, real forced-password-change login ---
    const judgeContext = await browser.newContext();
    const judgePage = await judgeContext.newPage();

    try {
      let selectRoleScanned = false;
      await loginAsJudge(judgePage, judgeA.email, judgeATempPassword, async (picker) => {
        if (mode === 'full') {
          await expect(picker.getByRole('button', { name: 'Juez', exact: true })).toBeVisible();
          await test.step('/select-role', async () => {
            await assertNoA11yViolations(picker, '/select-role');
          });
          selectRoleScanned = true;
        }
      });
      // The picker only appears while this judge holds two roles (granted in beforeAll). Fail
      // rather than lose the /select-role scan without notice.
      if (mode === 'full') expect(selectRoleScanned, '/select-role was not scanned').toBe(true);

      // --- /judge/tables ---
      const tableLink = judgePage.getByRole('link', { name: new RegExp('Mesa 1') });
      await expect(tableLink).toContainText('Orden sin fijar');
      await test.step('/judge/tables', async () => {
        await assertNoA11yViolations(judgePage, '/judge/tables');
      });

      // --- /judge/tables/:tableId (order not yet fixed) ---
      await tableLink.click();
      await judgePage.waitForURL(`**/judge/tables/${mesa1Id}`);
      await expect(judgePage.locator('li.sample-row')).toHaveCount(2);
      await test.step('/judge/tables/:tableId (order not fixed)', async () => {
        await assertNoA11yViolations(judgePage, '/judge/tables/:tableId (order not fixed)');
      });

      await judgePage.getByRole('button', { name: 'Fijar orden' }).click();
      const fixDialog = judgePage.getByRole('alertdialog', { name: 'Confirmar fijar orden' });
      await expect(fixDialog).toBeVisible();
      await fixDialog.getByRole('button', { name: 'Confirmar fijar orden' }).click();
      await expect(judgePage.locator('p.order-status--fixed')).toBeVisible();

      // --- /judge/tables/:tableId/discrepancies (empty state — no discrepancy needs to exist for
      // this route to render; DiscrepancyAlertComponent shows a "No hay discrepancias abiertas"
      // message) ---
      await judgePage.goto(`/judge/tables/${mesa1Id}/discrepancies`);
      await expect(
        judgePage.getByRole('heading', { name: 'Alertas de discrepancia' }),
      ).toBeVisible();
      await test.step('/judge/tables/:tableId/discrepancies (empty)', async () => {
        await assertNoA11yViolations(judgePage, '/judge/tables/:tableId/discrepancies (empty)');
      });

      await judgePage.goto(`/judge/tables/${mesa1Id}`);

      // --- /judge/tables/:tableId with the close button disabled and its reasons shown (SC-066) ---
      const disabledCloseButton = judgePage.getByRole('button', { name: 'Cerrar mesa' });
      await expect(disabledCloseButton).toHaveAttribute('aria-disabled', 'true');
      await disabledCloseButton.focus();
      await judgePage.keyboard.press('Enter');
      await expect(judgePage.locator('.close-table [role="alert"]')).toContainText(
        'faltan evaluaciones',
      );
      await test.step('/judge/tables/:tableId (close reasons shown)', async () => {
        await assertNoA11yViolations(judgePage, '/judge/tables/:tableId (close reasons shown)');
      });

      // --- /judge/tables/:tableId/samples/:beerEntryId ---
      const evaluateLink = judgePage.locator('a.evaluate-action');
      await expect(evaluateLink).toHaveCount(1);
      await evaluateLink.click();
      await judgePage.waitForURL(/\/judge\/tables\/[0-9a-fA-F-]+\/samples\/[0-9a-fA-F-]+$/);
      await expect(judgePage.locator('h1')).toHaveText(new RegExp('.+'));
      await test.step('/judge/tables/:tableId/samples/:beerEntryId', async () => {
        await assertNoA11yViolations(judgePage, '/judge/tables/:tableId/samples/:beerEntryId');
      });

      await fillEvaluationForm(judgePage);
      const [firstSubmit] = await Promise.all([
        judgePage.waitForResponse(
          (response) =>
            response.request().method() === 'POST' &&
            /\/api\/v1\/me\/tables\/.+\/evaluations$/.test(new URL(response.url()).pathname),
        ),
        judgePage.getByRole('button', { name: 'Enviar evaluación' }).click(),
      ]);
      expect(firstSubmit.status()).toBe(201);
      await judgePage.waitForURL(`**/judge/tables/${mesa1Id}`);

      // Second sample: needed so this judge's evaluation coverage of Mesa 1 is complete, which is
      // the close precondition (CloseTableRules — every active judge must have a submitted row for
      // every sample) that lets the organizer's competition reach Finalized below and expose
      // /dispatch.
      await submitEvaluationForNextSample(judgePage);
      await judgePage.waitForURL(`**/judge/tables/${mesa1Id}`);

      const closeButton = judgePage.getByRole('button', { name: 'Cerrar mesa' });
      await expect(closeButton).toBeVisible();
      await closeButton.click();
      const closeDialog = judgePage.getByRole('alertdialog', { name: 'Confirmar cierre de mesa' });
      await expect(closeDialog).toBeVisible();
      await closeDialog.getByRole('button', { name: 'Confirmar cierre de mesa' }).click();
      await expect(judgePage.locator('p.order-status--closed')).toBeVisible();
    } finally {
      await judgeContext.close();
    }

    if (mode === 'full') {
      // --- Finalize (InEvaluation -> Finalized) and reach /organizer/competitions/:id/dispatch ---
      await page.goto('/organizer/dashboard');
      await advanceCompetitionState(page, competitionName, 'Finalize');
      await expect(competitionRow(page, competitionName).locator('.badge')).toHaveText('Finalized');

      await competitionRow(page, competitionName).locator('a.competition-list-item').click();
      await page.waitForURL(new RegExp(`/organizer/competitions/${competitionId}/monitor$`));
      await page.getByRole('link', { name: 'Results & Dispatch' }).click();
      await page.waitForURL(new RegExp(`/organizer/competitions/${competitionId}/dispatch$`));
      await expect(page.getByRole('heading', { name: 'Results & Dispatch' })).toBeVisible();
      // Dispatch status rows populate asynchronously once the Finalize-triggered pipeline actually
      // starts — an active retry via the real "Refresh status" control (mirroring
      // us10-dispatch.spec.ts's toPass polling) is more robust under load than a single passive wait.
      await expect(async () => {
        await page.getByRole('button', { name: 'Refresh status' }).click();
        await expect(page.locator('tr[data-participant-id]').first()).toBeVisible();
      }).toPass({ timeout: 30_000 });
      await scanOrganizer('/organizer/competitions/:id/dispatch');
    }
  }

  test(
    'judge routes are free of WCAG 2.1 A/AA violations',
    { tag: '@smoke' },
    async ({ page, browser }) => {
      test.setTimeout(480_000);
      await journey(page, browser, 'judge');
    },
  );

  test('every route is free of WCAG 2.1 A/AA violations', async ({ page, browser }) => {
    // The sweep runs the whole organizer and judge journey on a dev-mode (unbundled, per-route JIT)
    // server; the generous ceiling leaves margin without masking an actual hang.
    test.setTimeout(600_000);
    await journey(page, browser, 'full');
  });
});

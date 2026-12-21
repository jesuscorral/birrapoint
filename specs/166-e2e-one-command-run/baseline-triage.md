# Baseline triage (full suite, `npm run e2e:stack -- --workers=2`)

Run on Windows 11, 2026-12-20, after resetting the local `birrapoint` database (approved).
21 tests: 16 failed, 5 passed, 17m17s, stack ready in 108 s. Report only: no test or app code changed.

Passed (5): us1 welcome/Keycloak hand-off, us1 unauthenticated deep link, us1 organizer login,
us3-import, us14-judge-import.

## Failures (16)

Group A, stale English selectors (13 tests). Decisive error: `locator.fill: Test timeout ... waiting
for getByLabel('Name')` (us2: `expect(getByRole('button',{name:'Next'})).toBeDisabled()`, element not
found). Class: test defect. Evidence: the wizard is Spanish, `basics-step.component.ts:82` "Nombre de
la competición", `:92` "Sede / ubicación", button "Siguiente"; `e2e/support/organizer-wizard.ts:50`
already uses the Spanish labels (which is why us3-import and us14 pass); us2 error-context snapshot
shows the Spanish form. Fix: use the shared `createCompetition` helper, or the Spanish labels
("Nombre de la competición", "Sede / ubicación", "Fecha de inicio", "Fecha de fin", "Siguiente").

| # | Spec and test | Failing line |
|---|---|---|
| 1 | us2-wizard.spec.ts:22 Next stays disabled until name/venue/dates are valid... | :39 `Next` button |
| 2 | us3-import-scale.spec.ts:155 500-row import with 20% style errors | :71 `Name` |
| 3 | us5-tables.spec.ts:115 rejects a COI assignment, flags BOS... | `Name` fill |
| 4 | us6-order.spec.ts:209 fixing the order in one judge session locks and reorders the other | `Name` fill |
| 5 | us7-offline.spec.ts:267 drafts survive an offline restart... | `Name` fill |
| 6 | us8-close.spec.ts:274 closing a complete table locks it for judges... | `Name` fill |
| 7 | us9-dashboard.spec.ts:215 dashboard reflects a submitted evaluation within 1s... | `Name` fill |
| 8 | us10-dispatch.spec.ts:263 finalizing closes the loop... | `Name` fill |
| 9 | us11-discrepancy.spec.ts:313 two judges 15 points apart... | `Name` fill |
| 10 | us12-removal.spec.ts:344 organizer removing a judge from a live table... | `Name` fill |
| 11 | us13-dashboard.spec.ts:95 lists owned competitions with correct state badges... | `Name` fill |
| 12 | us13-dashboard.spec.ts:148 confirming the advance-state action moves a Draft to Active... | `Name` fill |
| 13 | us13-dashboard.spec.ts:171 blocks advancing to Finalized while a table remains open | `Name` fill |

Group B, other causes (3 tests plus the a11y sweep counted below).

| # | Spec and test | Decisive error | Class | Evidence | Proposed fix |
|---|---|---|---|---|---|
| 14 | us1-auth.spec.ts:68 judge with a temporary credential is forced through password change... then lands on /judge/tables | `page.waitForURL('**/judge/tables')` timeout; page navigated to `/select-role` | Test defect | Realm default role includes ORGANIZER (`infra/keycloak/birrapoint-realm.json:30-36`), so every judge is dual-role; `src/app/core/auth/role-landing.ts:25-33` sends dual-role users to `/select-role`; screenshot shows the role picker "Tu cuenta tiene acceso como organizador y como juez" | After the password change click "Juez" on the picker, then assert `/judge/tables` |
| 15 | us4-judges.spec.ts:69 bulk-add emails incl. one duplicate... | `deliveryStatus.getByRole('button',{name:'Notificar jueces'}).click()` timeout (:127) | Test defect | Button text is `Notificar {{ pendingCount() }} jueces` (`judge-management.component.ts:95`), i.e. "Notificar 3 jueces" | Match `/^Notificar \d+ jueces$/` |
| 16 | a11y/routes.a11y.spec.ts:215 every route is free of WCAG 2.1 A/AA violations | `expect(getByRole('region',{name:'Filas importadas'})).toBeVisible()` failed after 5000 ms (:266) | Test defect (time budget) | Trace: `POST /api/v1/competitions/<id>/imports/beers` had no response yet, upload spinner still shown (screenshot). Solo rerun passed that step but hit the 480000 ms test timeout (8.8 min); no axe violation and no application error in either run | Explicit longer timeout on the upload expect; raise the test timeout or split the sweep |

No application defect found.

## Timings
- Stack ready, cold (nothing running): 61.5 s (other cold starts 90.5 s and 108.3 s). First start after the reset: 232 s including manual dashboard steps.
- Stack ready, external stack already up: 0.2 s. No separate warm-start measurement was taken.
- Full suite `--workers=2`: 17m17s (21 tests).

## T004 results (quickstart 1 to 4)
1. Cold start: pass. After the stop nothing answers on 4200, 5121, 8025; no new `node`, `dotnet`, `dcp` process.
2. External stack: pass ("external stack ... nothing started"), stack still up afterwards. Reuse is only reliable once `BASE_URL` answers (a probe made before :4200 was up started a second AppHost).
3. Readiness timeout (5 s): pass, exit 1, names PWA/API/Mailpit and the log path, nothing left running.
4. Ctrl+C: not verified (no way to send a real console Ctrl+C from automation on Windows).
- Leftover: the Mailpit session container survived `taskkill /T /F`; the script now removes new session containers (`newSessionContainers`). Keycloak keeps answering on :8081 with the AppHost down, so the external probe stays on `BASE_URL` only (research R-4 updated).
- Aspire's auto `npm install` rewrites `package-lock.json` on every AppHost start; reverted with `git checkout` after each run.

## Fix round 1 (decisions 1 to 4), status 2026-12-21

Applied: the 10 local `createCompetition` copies replaced by the shared helper; us2 and us13 Spanish
labels; us4 `/^Notificar \d+ jueces$/`; us1 judge test `test.fixme` (FR-002, ORGANIZER default role);
a11y upload expect 60 s; `captureBearerToken` moved to `support/api.ts`; `createOrganizerUser`; new
`us13-organizer-isolation.spec.ts` (@smoke, passes in 24 s). Not yet done: T015 split, T016 tags,
T017, T012, T018 (stopped, see below).

Verified green after round 1: us2, us13 "lists owned competitions", us13 "confirming the advance-state
action", us13-organizer-isolation. us1 judge: skipped (fixme).

New failures found (beyond decisions 1 to 4), all test defects (specs older than the UI redesign):

| Spec and test | Decisive error | Evidence | Proposed fix |
|---|---|---|---|
| us13-dashboard.spec.ts:154 blocks advancing to Finalized | `tableCard('Blocking Table')` not visible after `getByLabel('New table name')` + button `Add table` (:174) | Add-table form now in `table-board.component.ts:247-255` (bp-input, tile) | Align the selectors with the current table board markup |
| us4-judges.spec.ts:69 | `getByText('Se han notificado 3 juez(es).')` not visible (:128) | Message is now `Se enviarán {{ n }} invitaciones en breve.` (`judge-management.component.ts`, role=status) | Assert the new text |
| us7-offline.spec.ts:252 (same pattern in us8, seen) | `getByRole('heading',{name:'Import beer entries'})` not visible at `/organizer/competitions/<id>/import` (us7:270, us8:254) | Beer import is wizard step 4 now ("Importar cervezas", `Archivo de inscripciones (.xlsx)`, "Subir archivo"); the standalone English `/import` page no longer exists | Use `goToWizardStep`, `defineCategory` and the Spanish import labels as `us3-import` and the a11y spec do |

Expectation: us5, us6, us8, us9, us10, us11, us12 (and probably us7 after import) use the same
standalone `/import`, `/judges`, `/tables` pages (3 `goto` each) and will need the same migration, plus
the dual-role landing for every judge login (`/select-role`, same root cause as the us1 judge test:
`waitForURL('**/judge/tables')` after the password change; click "Juez" on the picker). The a11y
judge-routes smoke test needs both. This is a much larger rewrite than the 15 one-line fixes the
decisions assumed; waiting for direction before doing it.

## Fix round 2 (decisions A and B), status 2026-12-21

Done: stale specs migrated to the wizard-step helpers (`defineCategory`, `importEntries`,
`blindCodeForStyle`, new `notifyJudges`); shared `loginAsJudge` in `support/auth.ts` (FR-002 role
picker); `tables-assignment.xlsx` regenerated in the current import format (it was the old
ParticipantName/Style layout, no `Categoria`); us3-import-scale builds a current-format 500-row
file; a11y split (judge-routes `@smoke` + full sweep with `/select-role` and `/dispatch`); `@smoke`
on 10 tests (`npm run e2e:smoke -- --list` shows exactly those); text re-targets (us4 "Se enviarán N
invitaciones", us9 "Order fixed by", us11 judge/discrepancy Spanish strings, us12 ejection banner);
explicit timeouts where the 30 s default is too short (us5, us14, us3-import-scale, a11y upload).
No assertion removed or weakened.

Full run `--workers=2` after migration: 18 passed, 1 skipped (us1 judge fixme), 4 failed, 10m48s,
stack ready 64.6 s. After targeted fixes: us14, us3-import-scale and us11 pass individually.

Open (stopped here):

| Spec | Symptom | Classification |
|---|---|---|
| us5-tables.spec.ts:89 | `#beers-unassigned` token of the BOS judge's beer lacks `beer-token--bos-flagged` 5 s after the judge is seated, while the banner "1 entry flagged Not Valid for BOS." is shown (5 of 5 runs, with 120 s timeout) | Suspected application defect: `UpdateBosFlagsOnTableJudgesChanged` is an asynchronous MassTransit consumer (`Modules/BirraPoint.Organization/Integration/UpdateBosFlagsOnTableJudgesChanged.cs`), while `table-board.component.ts:928-936` refetches entries once right after the PUT response and never again, so a flag written later is not shown without a reload. Not proven: a probe that reloads after the check could not reach that point |
| us5 (probe runs, 2 of 2) | `#beers-<tableId>` of "Mesa 1" never appears after "Add table" x2 (screenshot: "Mesas (0)", tables gone) when the spec runs alone | Possibly the same board refresh race, intermittent; needs a decision |

Not done because of this: mutation checks (T017), two consecutive green full runs (T012), smoke run
time (T018). Gates: ng lint, format:check, test:scripts 7/7, check-no-task-ids pass.

## Fix round 3 (us5 split, no fixed waits, mutation checks, two full runs)

- us5 split: smoke test (COI rejection, detail modals, drag-and-drop) is green; the beer-token BOS-mark assertion lives unchanged in its own `test.fixme` test (FR-018), not smoke. "Mesas (0)" symptom did not occur in the smoke part.
- Fixed waits removed: `expectNoMailpitMessageTo` replaced by `expectNoNewMailpitMessageTo` (no sleep); us4 and us14 first `expect.poll` until the judge exists in Keycloak (`keycloakUserExists`, FR-014), then assert no new Mailpit message. Grep of `e2e/` finds only `test.setTimeout(...)` settings.

### Mutation checks (each smoke test fails when its behaviour is broken, then the mutation is reverted)

| Smoke test | Local mutation (reverted) | Failure observed |
| --- | --- | --- |
| us1 organizer login | `role-landing.ts` organizer landing path changed | `page.waitForURL` timed out |
| us3-import | wizard import summary text `Importadas:` changed | `toBeVisible` of 'Importadas: 3. Excluidas: 1.' not found |
| us5 table board | COI dialog aria-label changed | `alertdialog 'Conflict of interest'` not found |
| us7 offline | offline badge text changed | `toContainText('Modo sin conexión')` failed |
| us8 close | closed-table banner text changed | Expected "Mesa cerrada", received "Mesa abierta." |
| us10 dispatch | Results & Dispatch heading changed | heading `toBeVisible` not found |
| us11 discrepancy | banner "abierta" changed to "cerrada" | Expected "1 discrepancia abierta en esta mesa." |
| us13 organizer isolation | `Competitions/Get/Handler.cs` owner filter made always true | Expected 404, received 200 |
| us14 judge import | roster BJCP ID rendering blanked | Expected "10649-B" missing |
| a11y judge routes | `<img src>` without alt added to `/judge/tables` | axe violations reported for `/judge/tables` |

### Two consecutive full runs (`npm run e2e:stack -- --workers=2`)

- Run 1: 22 passed, 2 skipped (us1 judge fixme, us5 BOS fixme), 11.7 min, wall 803 s, stack ready in 90.4 s. Green.
- Run 2: 20 passed, 2 failed, 2 skipped, 10.4 min, wall 725 s, stack ready in 89.6 s. Not green:
  - us10 dispatch: `us10-dispatch.spec.ts:290`, second beer drag onto Mesa 1 did not land within 5 s.
  - us5 smoke: `us5-tables.spec.ts:234`, strict-mode violation: after the drop the same beer token existed twice (full token in Unassigned and mini token in Mesa 1) at click time.
  - Classification: drag-and-drop timing in test helpers (`pointerDrag` uses bounding boxes computed right after the previous drop settles; the board has not finished re-rendering), not an app defect. Pending decision before fixing.

### Fix round 3b: drag stability wait and two further full runs (`--workers=2`)

Added a layout-stability wait to every `pointerDrag` copy and an Unassigned-count-0 wait in us5 step 6. Two more full runs were not green:

- Run A: 21 passed, 1 failed (us8), 2 skipped, wall 783 s. Run B: 21 passed, 1 failed (us9), 2 skipped, wall 788 s.
- Both failures: `#beers-<tableId>` of "Mesa 1" never exists after creating the table (120 s timeout in `pointerDrag`). Classified as an application race, not a test defect: `table-board.component.ts` `loadAll()` replaces `tables` with the initial GET result (`this.tables.set(tables)`, ~line 674) and the board form is usable before that response arrives, so a table created in that window disappears when the stale load lands. This is also the earlier "Mesas (0)" symptom. Fixing it in the app or waiting for board readiness in the tests needs a decision.
- Smoke run (`npm run e2e:smoke`, no `--workers`, so Playwright default of 4 workers on this machine): 4 passed, 6 failed, 5.8 min. Failures are 5 s expect timeouts in wizard import steps under load (us1, us3, us10, us11, us14, a11y). Not comparable with the `--workers=2` runs; suggest `workers: 2` in the config.

### Fix round 4: shared board helper, two consecutive green full runs

- `pointerDrag` now lives once in `e2e/support/board.ts` (visibility and two-equal-boxes stability wait via `expect.poll`), with `dropBeerOnTable` (token appears in the target and leaves its origin list) and `addTable` (waits for the unassigned lists to be populated before creating a table, because the initial board load replaces the table list when it lands). All local copies removed. `workers: 2` set in `playwright.config.ts`.
- Full runs, `--workers=2`: green 22 passed / 2 skipped, 11.6 min (wall 847 s, stack ready 143.8 s) and green 22 passed / 2 skipped, 11.5 min (wall 852 s, stack ready 153.4 s). An earlier intermediate run was green too (776 s).
- One intermediate run failed with a burst of `fetch failed` / `other side closed` right after Keycloak restarted on its own (container start time 09:38, not started by this work) plus one us13-dashboard table-list wipe (that spec has no unassigned items, so `addTable` cannot sync on them).
- Smoke (`npm run e2e:smoke`), three attempts: not green. 4 workers: 6 failed (load). 2 workers: 3 failed (us10, us11, us13-isolation), then 2 failed (us11, us13-isolation); wall 444-449 s. Full runs pass the same tests.
  - us13 isolation: 30 s default test timeout exceeded when started cold alongside others (24 s alone); needs an explicit `test.setTimeout`.
  - us11 / us10: judge login with the emailed temporary password does not reach the forced password-change page (`#password-new`); Keycloak logged `invalid_user_credentials`. Cause not determined; only occurs in the smoke subset.

### Fix round 5: waitForBoardLoaded, workers 2 (CI override), reruns

- `waitForBoardLoaded` / `addTable` in `e2e/support/board.ts`; `workers: isCi ? undefined : 2`; explicit 90 s timeout on the organizer isolation smoke test.
- Targeted (us5, us13 isolation, us11): 3 passed, 1 skipped.
- Full runs: 21 passed / 1 failed (us6) / 2 skipped, 747 s; then 22 passed / 2 skipped, 12.3 min, wall 834 s. Not two consecutive green.
- Smoke: 9 passed, 1 failed (us10), wall 382 s (4.9 min test time).
- All remaining failures (us6 full, us10 smoke; earlier us11) are the same step: `loginAsJudge` does not reach `#password-new` with the emailed temporary password (`support/auth.ts:79`), Keycloak logs `invalid_user_credentials`. Suspected cause, unconfirmed: the invitation handler resets the judge's password on every send, so a second send (at-least-once delivery) invalidates the password read from the first email. Needs a decision: confirm via Mailpit message count per judge, then either read the latest invitation or track as an app defect.
- FR-156: `git diff --stat origin/main` over `src/` and `infra/` excluding e2e, scripts and package.json is empty (no production change).

### Investigation: judge temporary password rejected in smoke (support/auth.ts:79)

- Observed: smoke attempt A 10/10 green; attempt B 9/10, us10 failed at `loginAsJudge`. A Mailpit watcher recorded every message: each judge received exactly one invitation (us10 judge: one message, 11:38:47.021, parsed temporary password present). Keycloak logged one `LOGIN_ERROR invalid_user_credentials` for that user at 11:39:14, 27 s after the email. So not a duplicate send, not a wrong-message search, not a parsing issue.
- Root cause (app, documented in code): `ProvisionJudgeAccountConsumer` (`Judges/Jobs/ProvisionJudgeAccountConsumer.cs`) and `SendInvitationConsumer` run in parallel on separate endpoints and both call `EnsureUserWithTemporaryPasswordAsync`, which resets the password. Provisioning checks the invitation is still Pending before Notify commits, then calls Keycloak; if that call lands after the send's reset + email, the emailed password is dead. The class remarks call this the "residual window". On a cold stack (smoke starts right after startup) Keycloak calls are slow, the window opens; warm full runs rarely hit it. `Notify` only queues the competition's own judges, so other specs do not interfere.
- Proposed fix, app: provisioning should only create the account and role, never reset or issue a password (the send already generates its own), removing the race. Test-side mitigation (not applied): `notifyJudges` first polls `keycloakUserExists` for the competition's judges. It narrows but does not close the window.

#### Follow-up: resend hypothesis checked (second reproduction)

- Attempt E (watcher on Mailpit): us10 failed again at `loginAsJudge`. The us10 judge received exactly one invitation (11:50:07.453), Keycloak logged one `LOGIN_ERROR invalid_user_credentials` at 11:50:38. No second email, so a retry/resend after a failed `MarkSent` or a failed attempt did not happen. The helper takes the first search hit (Mailpit lists newest first); with one message that is moot, so reading the newest email would not have changed this outcome.
- In both failing runs the us10 judge's invitation and the two a11y judges' invitations share the same millisecond `Created` time, i.e. the send consumers ran as one burst after a cold start; the parallel provisioning consumer runs in that same burst, matching the documented residual window.
- Not obtainable: API consumer logs and the invitation row (attempt/error fields). The default AppHost log lives in `test-results/`, which Playwright empties when it starts, so it is lost after a run that executes tests; the log path should default outside the output directory.

### Fix round 6: notifyJudges waits for provisioning, log path, final runs

- `notifyJudges` polls until each judge exists in Keycloak with a password credential before notifying; AppHost log now defaults to `e2e-logs/apphost.log` (gitignored, outside Playwright's output folder).
- The wait gives no protection for judges pre-created by `createJudgeUser` (all judge-login specs): their credential exists before provisioning runs, so the poll passes at once. us10 (and sometimes us11) still fail in smoke because of the app race tracked separately.
- Targeted us10/us11/us6: 2 passed, 1 failed (us10). Smoke: 10 passed (wall 395 s, 5.2 min), then 8 passed / 2 failed (us10, us11; wall 350 s). Full runs `--workers=2`: 22 passed / 2 skipped twice in a row (wall 764 s and 735 s).

### Fix round 7: credential-reset signal for pre-created judges

- Keycloak keeps the password credential id on `reset-password` and only changes `createdDate` (verified against the local realm), so `notifyJudges` compares the credential `createdDate` with the value recorded by `createJudgeUser`; app-created accounts are ready once they hold a password. 90 s timeout; failure says provisioning (R-20) has not reset the password yet.
- Targeted us10/us11/us6: 3 passed (240 s). `us10 --repeat-each=3`: 2 failed, 1 passed; the failures are a collision of the repeats on the fixture's fixed participant addresses (Mailpit search returns another repeat's result email), not a product or suite defect; judge login passed in all three.
- Smoke: 10 passed (wall 388 s, 5.0 min), 10 passed (wall 356 s, 4.6 min). Full runs `--workers=2`: 22 passed (wall 726 s, 10.8 min) and 22 passed (wall 742 s, 11.1 min), 2 skipped each.

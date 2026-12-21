# Tasks: One-command E2E run, smoke journeys and a green baseline

**Input**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [quickstart.md](./quickstart.md). No living-contract change (no endpoint, event or entity). Issue #166.
**Tests**: mandatory and first (constitution Principle III). Script tests are verified failing before the script; smoke tests are proven able to fail by the mutation check (FR-155).

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- Task ids stay in this file, commits and PRs. Never in code, comments or test names; cite FR-/SC-/US instead.
- Paths: web app `src/Birrapoint.Web/` (= `Web/`), suite `Web/e2e/` (= `e2e/`).
- Owner: qa-engineer for every code task; docs-keeper for Phase 6.

## Phase 1: One-command run — US36

### Tests first

- [X] T001 [US36] `Web/scripts/e2e-stack.test.mjs` (`node:test`): `parseArgs` passes runner args through and `--smoke` adds `--grep @smoke`; `stopCommand('win32', pid)` = `taskkill /PID <pid> /T /F`, `stopCommand('linux', pid)` = group signal `-pid` (`SIGINT`, then `SIGKILL`); `summarizeReadiness` names every service that never answered plus the log path; `DEFAULTS` equal the defaults in `e2e/support/env.ts` (read as text). Run → fails (module missing) (FR-146–FR-148)

### Implementation

- [X] T002 [US36] `Web/scripts/e2e-stack.mjs`: probe `BASE_URL`; start `dotnet run --project ../Aspire/BirraPoint.AppHost --launch-profile http` with `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true`, log to `e2e-logs/apphost.log` (`E2E_STACK_LOG`); readiness of the 4 URLs (`E2E_STACK_TIMEOUT_MS`, default 10 min); run `playwright test -c e2e <args>`; stop in `finally` and on `SIGINT`/`SIGTERM` only when started here; print stack-ready time; warn if `package-lock.json` changed (research R-1–R-4). T001 green (FR-146, FR-147)
- [X] T003 [US36] `Web/package.json`: `e2e:stack`, `e2e:smoke`, `test:scripts` (FR-148)
- [X] T004 [US36] Verify quickstart scenarios 1–4 on Windows; record whether a Windows tree kill leaves an `ng serve` process or Mailpit session container (research R-4) and adjust the stop sequence if it does

## Phase 2: Shared settings and config — US37

- [X] T005 [P] [US37] `e2e/support/env.ts` (`BASE_URL`, `API_BASE_URL`, `KEYCLOAK_ORIGIN`, `MAILPIT_ORIGIN`, env overrides, localhost defaults) (FR-150)
- [X] T006 [P] [US37] `e2e/support/mailpit.ts`: search + wait helpers on `expect.poll`/`toPass`, asserting `messages.length`, explicit timeout and failure message (FR-151)
- [X] T007 [US37] `e2e/playwright.config.ts`: drop `webServer`; `baseURL` from `env.ts`; CI: `failOnFlakyTests`, `retries: 1`, reporters list + html (`open: 'never'`) + junit (`test-results/junit.xml`); `trace: 'retain-on-failure'`, `screenshot: 'only-on-failure'`, `video: 'retain-on-failure'`; update header comment (FR-149)
- [X] T008 [US37] Replace origin constants in all specs, `support/auth.ts`, `support/keycloak-admin.ts` with `env.ts`; `us1-auth` URL regexes from `BASE_URL` (FR-150)
- [X] T009 [US37] Replace per-spec Mailpit pollers with `support/mailpit.ts` (us4, us6, us7, us8, us9, us10, us11, us12, us14, a11y) (FR-151)
- [X] T010 [US37] Remove fixed sleeps: `us12-removal` (500 ms), `us7-offline` (500 ms, 1000 ms) → waits on the observable state (FR-151)

## Phase 3: Baseline — US37

- [X] T011 [US37] Full run through `e2e:stack`; for every failure classify test vs app defect and **stop and ask the user** before changing either; app defects → new issues (FR-152)
- [X] T012 [US37] Full run `--workers=2` twice in a row green, no flaky (SC-053); record times (FR-157)

## Phase 4: Smoke subset — US38

- [X] T013 [P] [US38] Move `captureBearerToken` from `us8-close.spec.ts` to `e2e/support/api.ts`; `createOrganizerUser` + cleanup in `support/keycloak-admin.ts` (role `ORGANIZER`, same pattern as `createJudgeUser`)
- [X] T014 [US38] New `e2e/us13-organizer-isolation.spec.ts` (`@smoke`): organizer A creates a competition; organizer B (created via T013) does not see it on the dashboard; B on `/organizer/competitions/<id>` never sees its name/data; `GET /api/v1/competitions/<id>` with B's token → `404`; B deleted after. Header cites FR-050 and the out-of-scope `404` rule as backfill (FR-153)
- [X] T015 [US38] Split `e2e/a11y/routes.a11y.spec.ts`: judge routes test (`@smoke`) and full sweep (organizer + judge + `/select-role`), shared setup inside the file (FR-154)
- [X] T016 [US38] `{ tag: '@smoke' }` on: us1 organizer login, us1 judge temporary credential, us3-import, us14-judge-import, us5-tables, us7-offline, us11-discrepancy, us8-close, us10-dispatch (FR-153); `npm run e2e:smoke -- --list` shows exactly these + T014 + T015 judge test
- [X] T017 [US38] Mutation check per smoke test (11): local uncommitted break, run the test, capture the failure message, revert with `git checkout -- <file>`, report each (FR-155, SC-054)
- [X] T018 [US38] Re-run full suite once after Phases 2–4 (green) and `e2e:smoke` (green); record smoke time (FR-157)

## Phase 5: Gates

- [X] T019 `npm run test:scripts`, `npx ng lint`, `npm run format:check`, `npx jest` (unchanged, sanity) green; `bash .github/scripts/check-no-task-ids.sh` green; `grep` checks of quickstart 6 (SC-055); `git diff --stat origin/main -- src/ infra/` lists only `Web/e2e/`, `Web/scripts/` and `Web/package.json` (FR-156)

## Phase 6: Docs (docs-keeper)

- [X] T020 [P] `specs/001-birrapoint-mvp/quickstart.md` run section: `e2e:stack`, `e2e:smoke`; `CLAUDE.md` Commands (`npm run e2e:stack`, `npm run e2e:smoke`; plain `npm run e2e` needs a running stack); `.claude/agents/qa-engineer.md` E2E run line
- [X] T021 [P] `Docs/arquitectura_viva.md`: testing table (one-command run, smoke subset, measured times); Known gaps: drop "fragile" and the `/select-role` gap, keep "not in CI" for #167

## Dependencies

T001 → T002 → T003 → T004. T005, T006 parallel; T007–T010 after T005/T006. Phase 3 after Phase 1–2. Phase 4 after T012. T017 after T014–T016. Phase 5–6 last.

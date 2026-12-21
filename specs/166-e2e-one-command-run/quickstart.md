# Quickstart: One-command E2E run, smoke journeys and a green baseline

Prereqs: Docker running, .NET 10 SDK, Node 24, `npm ci` and `npx playwright install chromium` done in
`src/Birrapoint.Web`. All commands from `src/Birrapoint.Web`.

## 1. Cold start (US36, SC-052)

1. Nothing on :4200 (no AppHost running).
2. `npm run e2e:stack -- e2e/us2-wizard.spec.ts`
3. Expect: stack starts, readiness lines for PWA, API, Keycloak realm, Mailpit, then the test runs;
   the script prints the stack-ready time; `e2e-logs/apphost.log` exists.
4. After exit: :4200, :5121, :8081 and :8025 no longer answer; no `ng serve` or AppHost process left
   (`tasklist | findstr /i "node dotnet BirraPoint"` on Windows, `pgrep -af "ng serve|AppHost"` on Linux).
   Persistent `postgres`/`keycloak` containers remaining is expected (ADR-0013).

## 2. External stack reuse (US36)

1. `dotnet run --project ../Aspire/BirraPoint.AppHost` in another terminal; wait until up.
2. `npm run e2e:stack -- e2e/us2-wizard.spec.ts`
3. Expect: "external stack" message, no second AppHost; after exit the stack is still up.

## 3. Readiness timeout (US36 scenario 3)

1. With the stack down: `E2E_STACK_TIMEOUT_MS=5000 npm run e2e:stack -- --list`
2. Expect: exit 1, message names the services that did not answer and the log path; nothing left running.

## 4. Interrupt (edge case)

1. `npm run e2e:stack`; press Ctrl+C during the run.
2. Expect: same clean state as scenario 1 step 4.

## 5. Smoke subset (US38, FR-153)

1. `npm run e2e:smoke -- --list`
2. Expect exactly: us1 organizer login, us1 judge temporary credential, us3-import, us14-judge-import,
   us5-tables, us7-offline, us11-discrepancy, us8-close, us10-dispatch, the organizer-isolation spec,
   and the judge-routes accessibility test.
3. `npm run e2e:smoke` passes.

## 6. Baseline (US37, SC-053, SC-055)

1. `npm run e2e:stack -- --workers=2` twice in a row: both green, no test listed as flaky.
2. `grep -rn "waitForTimeout" e2e` → nothing; `grep -rn "localhost:" e2e | grep -v support/env.ts` → nothing.

## 7. CI mode (FR-149)

1. `CI=1 npm run e2e:stack -- e2e/us2-wizard.spec.ts`
2. Expect `playwright-report/` (not opened) and `test-results/junit.xml`; on a failing test its trace,
   screenshot and video under `test-results/`.

## 8. Script unit tests

`npm run test:scripts` → all pass.

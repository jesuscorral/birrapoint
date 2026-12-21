# Research: One-command E2E run, smoke journeys and a green baseline

Sources: Aspire docs (aspire.dev via the Aspire MCP: JavaScript apps, AppHost configuration, resource
lifetimes, `aspire stop`), Playwright docs (Context7, `/websites/playwright_dev`, installed 1.61.1),
the repository (`AppHost.cs`, `launchSettings.json`, `e2e/**`).

## R-1 Starting the stack without a development certificate

- **Decision**: `dotnet run --project src/Aspire/BirraPoint.AppHost --launch-profile http` with
  `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true` in the child environment. The `http` profile already exists
  (dashboard `http://localhost:15017`, OTLP `:19165`, resource service `:20201`).
- **Rationale**: the dashboard address must be `https` unless `ASPIRE_ALLOW_UNSECURED_TRANSPORT` (or
  `AllowUnsecuredTransport`) is true (aspire.dev, AppHost configuration). CI runners have no trusted dev
  certificate. The app endpoints the tests use (PWA :4200, API :5121, Keycloak :8081, Mailpit :8025)
  are already plain `http`.
- **Alternatives**: `aspire run` (needs the Aspire CLI installed in CI; one more tool); `dotnet
  dev-certs https --trust` in CI (not possible headless on Linux without extra steps).

## R-2 Does the JavaScript resource install npm packages by itself?

- **Finding**: yes. `AddJavaScriptApp` uses npm by default and "package managers automatically install
  dependencies by default" in run mode (aspire.dev, "Auto-install by default"); `npm ci` is used only
  when publishing. So every AppHost start runs `npm install` in `src/Birrapoint.Web` before `ng serve`.
- **Consequences**: (a) locally it is a no-op when `node_modules` is current, but it costs time and can
  rewrite `package-lock.json` if it drifts; (b) in CI (#167) it runs after `npm ci --ignore-scripts`, so
  install time is paid twice. The one-command run records the stack start time so the cost is visible
  (FR-157).
- **Decision**: no AppHost change in this feature (FR-156 only allows a Keycloak health check). The
  one-command run checks after the run that `package-lock.json` is unchanged and warns if not. If the
  measured cost is material for the PR job, #167 proposes `WithNpm(install: false)` (or an equivalent
  configuration switch) to the user as a separate AppHost change.

## R-3 Readiness

- **Decision**: poll each URL with Node's built-in `fetch` (1 s interval, 5 s per-request timeout,
  overall limit 10 min by default, `E2E_STACK_TIMEOUT_MS` override) until it answers `2xx`:
  `BASE_URL/`, `API_BASE_URL/health`, `KEYCLOAK_ORIGIN/realms/birrapoint/.well-known/openid-configuration`,
  `MAILPIT_ORIGIN/api/v1/info`. Keycloak is probed on the realm discovery document, not the port,
  because the realm import completes after the port opens.
- **Reuse rule**: if `BASE_URL` answers before anything is started, the stack is external: nothing is
  started, readiness of the other three is still awaited (so a half-up stack fails with the name of the
  missing service, not with test timeouts), and nothing is stopped afterwards.
- **Fallback (FR-156)**: only if Keycloak readiness proves unreliable, add an HTTP health check on the
  Keycloak resource and `WaitFor(keycloak)` on the API.

## R-4 Stopping only what was started, on Windows and Linux

- **Decision**: spawn the AppHost with `detached: true` on Linux (own process group) and stop it with
  `SIGINT` to the group (the AppHost handles Ctrl+C and tears down session resources in order), then
  `SIGKILL` to the group after a 30 s grace period. On Windows, Node's `kill` terminates forcefully and
  console signals cannot be sent to another console, so stop with `taskkill /PID <pid> /T /F`.
  Stop runs on normal exit, on runner failure and on `SIGINT`/`SIGTERM` of the script.
- **Persistent resources**: `postgres` and `keycloak` are `ContainerLifetime.Persistent` (ADR-0013):
  they survive the AppHost by design. **Observed on Windows (2026-12-20)**: the Keycloak container keeps
  answering on :8081 (302) and Postgres keeps running after the AppHost is gone; only the AppHost-proxied
  endpoints (PWA :4200, API :5121, Mailpit :8025) stop. So a running Keycloak never means "stack up":
  the external-stack probe is on `BASE_URL` (:4200) only, and a run started with Keycloak already up
  still starts the AppHost (verified). This is "stops only what it started"; persistent containers are
  reused on the next run.
- **Observed leftover (Windows)**: `taskkill /PID <pid> /T /F` kills the AppHost, DCP and `ng serve`
  trees (no new `node`/`dotnet`/`dcp` process remained), but the Mailpit session container
  (`com.microsoft.developer.usvc-dev.persistent=false`) was left running with its port proxy gone. DCP only
  removes such orphans at the next AppHost start. **Decision**: the script snapshots the session
  containers before starting the AppHost and, after stopping it, `docker rm -f` those that are new
  (`newSessionContainers`), so nothing this run created is left behind.
- **To verify during implementation**: after a Windows tree kill, no `ng serve` node process and no
  session container (Mailpit) is left; Mailpit's :8025 is a proxied endpoint, so a leftover container
  would not block the next run's port, but it must not accumulate. If it does, stop the AppHost
  process without `/T` first so DCP cleans up, then tree-kill after a grace period.
- **Alternatives**: `aspire stop --apphost <csproj>` (graceful on both systems, but needs the Aspire
  CLI); a `tree-kill` package (new dependency, Principle V).

## R-5 Runner configuration

- **Decision** (`playwright.config.ts`): no `webServer` block — the stack (Aspire's `frontend`
  resource) is the only server on :4200; running `npm run e2e` without the stack fails fast with
  connection refused, which `e2e:stack` exists to avoid. `baseURL` from `env.ts`. In CI:
  `failOnFlakyTests: true` (Playwright ≥ 1.52), `retries: 1`, `forbidOnly`, reporters `list`,
  `html` with `open: 'never'`, `junit` to `test-results/junit.xml`; always `trace: 'retain-on-failure'`,
  `screenshot: 'only-on-failure'`, `video: 'retain-on-failure'`. Locally `retries: 0`.
- **Tags**: `test('…', { tag: '@smoke' }, async …)`; `--grep @smoke` selects them (Playwright docs,
  annotations). A `test.describe` can carry the tag when every test in it is smoke.

## R-6 Shared settings and Mailpit helper

- **Decision**: `e2e/support/env.ts` exports `BASE_URL`, `API_BASE_URL`, `KEYCLOAK_ORIGIN`,
  `MAILPIT_ORIGIN` (`process.env[…] ?? 'http://localhost:<port>'`); the stack script imports the same
  defaults (plain `.mjs` duplicates four literals; a test asserts they match). `e2e/support/mailpit.ts`
  exposes search/wait helpers built on `expect.poll` (or `expect(...).toPass`) with explicit timeouts
  and messages; asserts on `messages.length`, never the whole-mailbox `total`.
- **Fixed sleeps**: `us12-removal.spec.ts:562` (500 ms) and `us7-offline.spec.ts:451` (500 ms),
  `:491` (1000 ms) are replaced by waits on the observable state they stand for.

## R-7 Script tests

- **Decision**: `node:test` (built in, no dependency) for the script's pure parts: argument
  pass-through, smoke grep, readiness result reporting, stop-command selection per platform, env
  defaults matching `env.ts`. Run with `node --test scripts/`. The end-to-end behaviour (start, reuse,
  stop) is verified by running it (quickstart).

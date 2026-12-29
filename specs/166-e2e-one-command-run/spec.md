# Feature Specification: One-command E2E run, smoke journeys and a green baseline

**Feature Branch**: `feature/166-e2e-one-command-run`

**Created**: 2026-12-20

**Status**: Approved

**Input**: GitHub issue #166 — "test(e2e): one-command E2E run, smoke journeys and a green baseline". The Playwright E2E + axe suite (`src/Birrapoint.Web/e2e`) needs the Aspire stack started by hand and is known to be fragile, so neither agents nor CI can use it as a check. Goal: tests are the contract — runnable in one command, deterministic and fast enough for pull requests. No production behaviour changes. Wiring the suite into CI is #167; protecting the specs from silent edits is #168.

**Baseline**: `specs/001-birrapoint-mvp/` (US1–US14, FR-001–FR-065, SC-001–SC-013) and the later feature specs up to `specs/151-jobs-on-masstransit/` (last ids User Story 35, FR-145, SC-051). Ids in this spec continue that sequence. They describe how the end-to-end suite is run and what it proves, not product behaviour: no product requirement is added or changed. The existing E2E scenarios (`quickstart.md`, one per story) stay the acceptance bar; this spec makes them runnable and trustworthy.

## Clarifications

### Session 2026-12-20

- Q: Which tests form the smoke subset? → A: J1 organizer setup: us1 organizer login, us3-import, us14-judge-import, us5-tables; J2 judge offline: us1 judge temporary credential, us7-offline; J3 discrepancy to close: us11-discrepancy, us8-close; J4 finalize to dispatch: us10-dispatch; J5 new two-organizer isolation spec; plus the new judge-route accessibility test. Everything else (us1 PKCE and deep-link tests, us2, us3-import-scale, us4, us6, us9, us12, us13, full a11y sweep) runs only in the full suite (FR-153, FR-154).
- Q: Baseline failures (FR-152)? → A: 15 of 16 are test defects and are fixed in the tests: specs with English wizard selectors use the shared wizard helper, us4 matches the counted "Notificar N jueces" label, the a11y upload wait gets an explicit timeout and the sweep split (FR-154) removes the 480 s overrun. The us1 judge temporary-credential test fails because every app-provisioned judge also holds ORGANIZER (application defect, #171): the test keeps its FR-002 assertion, is marked fixme citing FR-002 until #171 lands, and leaves the smoke subset meanwhile; J2 is covered by us7-offline.
- Q: Specs stale against the redesigned UI (standalone import/judges/tables pages replaced by wizard steps and the table board, changed messages)? → A: Migrate them in this feature to the shared wizard-step helpers; each assertion keeps its FR, only the path to it changes; any assertion that would be removed or weakened is reported to the user first.
- Q: Judge logins landing on the role picker (#171)? → A: The shared judge login helper chooses the judge workspace when the picker appears (the FR-002 dual-role flow); the us1 judge fixme remains the FR-002 single-role assertion.
- Q: us5 never shows the Not-valid-for-BOS token mark? → A: Application defect (#172: the asynchronously written FR-018 flag is not reflected on the board without a reload). us5 is split: COI rejection, detail modals and drag-and-drop stay one smoke test; the token-mark assertion moves unchanged to its own test, marked fixme citing FR-018 until #172 lands.
- Q: "No invitation yet" checks used a fixed 2 s window? → A: Replaced by a sync point: poll until the background provisioning of the judge is visible in Keycloak (FR-014), then assert zero emails; no fixed window remains (FR-151).
- Q: Fixed sleeps outside us12? → A: us7-offline also has two; FR-151 removes every one.

### Session 2026-12-21

- Q: Second full run failed us10 and us5 smoke on consecutive beer drags (drop not landed; token briefly in both Unassigned and Mesa 1)? → A: Test defect (positions measured before the board re-rendered). Fixed in the tests: one shared pointer-drag helper waits for stable source/target boxes, and each drop waits for the token to leave Unassigned before the next step; no app change, assertions unchanged (FR-151, FR-152).
- Q: us8/us9 intermittently never saw the "Mesa 1" list (a table created before the board's initial load resolves is replaced by the late load)? → A: Application defect (#173). Tests wait for the board to finish loading (unassigned beers visible) in a shared helper before adding tables, as a user would; no assertion removed. Local `workers` set to 2 (4 saturates the local stack).
- Q: Judge temporary-password login intermittently fails (`invalid_user_credentials`), mostly in smoke after a cold start? → A: Application defect (#174: a late account provisioning resets the temporary password the invitation email just sent). The shared notify helper waits until every judge of the competition exists in Keycloak with provisioning finished before notifying; no assertion changed.

## User Scenarios & Testing *(mandatory)*

Actors: developers and coding agents who change the product and need a fast, trustworthy end-to-end
check, and the CI pipeline (#167) that will run the same command. Organizers, judges and participants
see no change.

### User Story 36 - The end-to-end suite runs with one command (Priority: P1)

A developer or agent runs one command from the web app folder. If the local stack is not running, the
command starts it, waits until every service the tests talk to answers, runs the end-to-end tests with
any arguments passed through, and stops only what it started. If the stack is already running, the
command reuses it and leaves it running.

**Why this priority**: Without it nobody — agent or CI — runs the suite, so it proves nothing.

**Independent Test**: With nothing running, run the command with a single spec; check the stack comes
up, the spec runs, the stack is gone afterwards and a log of the stack start exists. Start the stack by
hand, run the command again; check it does not start a second stack and the stack is still up after.

**Acceptance Scenarios**:

1. **Given** no stack running, **When** the one-command run is started, **Then** it starts the stack, waits until the web app, the API health endpoint, the identity provider's realm discovery document and the mail catcher all answer, runs the tests and, when they finish (pass, fail or interrupted), stops the stack process and everything it spawned.
2. **Given** a stack already answering on the web app port, **When** the one-command run is started, **Then** it starts nothing, runs the tests against that stack and leaves it running.
3. **Given** the stack does not become ready within its time limit, **When** the run gives up, **Then** it names the services that never answered, points to the stack log file, stops what it started and exits non-zero.
4. **Given** the smoke variant of the command, **When** it runs, **Then** only the tests tagged as smoke run.
5. **Given** Windows or Linux, **When** the command runs, **Then** it behaves the same, needs no development certificate and adds no new package dependency.

---

### User Story 37 - The full suite is green and deterministic (Priority: P1)

The full end-to-end suite passes twice in a row through the one-command run. Service addresses come
from one place and can be overridden by environment variables; waiting for emails or other
asynchronous effects polls for the expected state instead of sleeping a fixed time.

**Why this priority**: A red or flaky suite cannot be a gate; this is the baseline the smoke gate and
the nightly run (#167) rely on.

**Independent Test**: Run the full suite twice through the one-command run; both runs pass. Search the
suite for fixed sleeps and hard-coded service addresses outside the shared settings; find none.

**Acceptance Scenarios**:

1. **Given** the current suite, **When** it runs twice in a row through the one-command run, **Then** every test passes both times without retries.
2. **Given** a test that fails during the baseline work, **When** it is triaged, **Then** it is first classified as a test defect or an application defect and the user decides before either is changed; application defects become separate issues.
3. **Given** the suite, **When** it is searched, **Then** service origins (web app, API, identity provider, mail catcher) are defined once with today's local values as defaults and environment-variable overrides, and no test waits a fixed time.
4. **Given** the run is in CI mode, **When** a test passes only on retry, **Then** the run fails as flaky; one retry is allowed; list, HTML (never auto-opened) and JUnit reports are written; trace, screenshot and video are kept for failed tests.

---

### User Story 38 - A smoke subset covers the critical journeys and fails when they break (Priority: P1)

A tagged smoke subset covers the critical organizer and judge journeys plus the accessibility check of
every judge route. Each smoke test is proven to catch a regression: breaking the feature it covers makes
it fail with a message that names what went wrong.

**Why this priority**: The smoke subset is what gates every pull request (#167); a test that cannot fail
is not a gate.

**Independent Test**: Run the smoke command; only the approved journeys and the judge-route
accessibility check run. For each, break the feature locally (uncommitted), run it, read the failure,
revert.

**Acceptance Scenarios**:

1. **Given** the approved journey list (FR-153), **When** the smoke command runs, **Then** exactly those tests run.
2. **Given** the accessibility sweep, **When** it is split, **Then** the judge routes form a smoke test and the full sweep (organizer and judge routes, plus the role selection screen) runs outside the smoke subset.
3. **Given** two organizers, **When** the second opens the dashboard or the first organizer's competition address, **Then** the competition is not listed and the address answers as not found.
4. **Given** each smoke test, **When** the feature it covers is broken on purpose, **Then** the test fails with a message that points at the broken behaviour, and the break is reverted and reported.

### Edge Cases

- The web app port answers but another service is down (stack half up from an earlier session): the run reuses the stack and the readiness wait names the missing service instead of letting tests time out (FR-146).
- The run is interrupted (Ctrl+C, CI cancel): the stack it started is still stopped, including child processes such as containers' supervisor and the dev server (FR-147).
- The stack's web app resource would install npm packages by itself: checked, and the run avoids a second install or a conflicting one (FR-147).
- A second dev server: when the stack is external, the test runner must not start its own web server on the same port (FR-149).
- Keycloak answers its port before the realm is imported: readiness waits for the realm discovery document, not the port (FR-146). Only if that still proves unreliable does the stack get a health check and dependency wait (FR-156).
- Accessible names or element ids the specs rely on: never changed by this feature; if one must change, work stops and the user is asked (FR-156).

## Requirements *(mandatory)*

### Functional Requirements

- **FR-146**: A one-command run (`npm run e2e:stack -- <runner args>` from the web app folder) MUST start the local stack only if nothing answers on the web app port, then wait until the web app (:4200), the API health endpoint (:5121/health), the Keycloak realm discovery document (:8081/realms/birrapoint/.well-known/openid-configuration) and Mailpit (:8025) all answer, then run the end-to-end runner with the given arguments, and exit with the runner's exit code. On a readiness timeout it MUST name the services that did not answer and the log file, and exit non-zero.
- **FR-147**: The one-command run MUST be a plain Node script in the web app's `scripts/` folder with no new dependency (Principle V), working on Windows and Linux. It MUST start the stack with the `http` launch profile and unsecured transport allowed (no development certificate), write the stack output to a log file, and stop only what it started by killing the whole process tree, also when the run is interrupted. Whether the stack's JavaScript resource installs npm packages by itself MUST be checked and recorded in the plan.
- **FR-148**: A smoke command (`npm run e2e:smoke`) MUST be the one-command run restricted to tests tagged `@smoke`.
- **FR-149**: The runner configuration MUST NOT start its own web server when the stack is external (no collision with the stack's :4200). In CI mode it MUST fail flaky tests, allow one retry, write list, HTML (never opened) and JUnit reports, and keep trace, screenshot and video for failed tests.
- **FR-150**: The service origins (`BASE_URL`, `API_BASE_URL`, `KEYCLOAK_ORIGIN`, `MAILPIT_ORIGIN`) MUST be defined once in `e2e/support/env.ts`, read from environment variables with today's localhost values as defaults, and every spec and support helper MUST use them instead of its own copy.
- **FR-151**: One Mailpit helper (`e2e/support/mailpit.ts`) MUST replace the per-spec Mailpit pollers, waiting by polling for the expected state. No fixed sleep (`waitForTimeout` or equivalent) MUST remain in the suite.
- **FR-152**: The full suite MUST pass twice in a row through the one-command run. Every failure met on the way MUST be classified as a test or an application defect and the user MUST decide before either is changed; application defects become separate issues.
- **FR-153** *(amended by FR-326, FR-328, FR-334)*: The approved smoke journeys MUST carry the `@smoke` tag (tags only, no issue or task ids): (J1) organizer login, the beers step (US77), us14 judge import, us5 tables; (J2) us7 offline evaluation replayed without duplicates (the us1 judge temporary-credential test joins once #171 is fixed); (J3) us11 discrepancy and consensus, us8 table close; (J4) us10 finalize and dispatch; (J5) a new spec with two organizers in which the second neither sees the first one's competition on the dashboard nor reaches its address (not found), the second organizer created and removed through the Keycloak admin test helper; plus the judge-route accessibility test (FR-154). No other test is tagged.
- **FR-154**: The accessibility sweep MUST be split: the judge routes (Constitution VIII gate) MUST be a smoke test; the full sweep MUST remain outside the smoke subset and MUST also cover the role selection screen (`/select-role`).
- **FR-155**: For each smoke test the covered feature MUST be broken on purpose locally (uncommitted), the test MUST be seen failing with a message that points at the broken behaviour, the break MUST be reverted, and each case MUST be reported.
- **FR-156**: No production behaviour, production code or Terraform MUST change, and no accessible name or element id the specs rely on MUST change (if one must, work stops and the user is asked). The stack definition MUST stay as it is unless readiness proves unreliable, in which case only a Keycloak HTTP health check plus a dependency wait MAY be added.
- **FR-157**: The measured times of the stack start, the smoke run and the full run with two workers (the size of a standard CI runner) MUST be reported.

### Key Entities

- **Stack**: the local application host and the services it starts (database, identity provider, mail catcher, API, web app).
- **Smoke journey**: one end-to-end test tagged `@smoke`, covering one critical user journey; together they form the pull-request gate (#167).
- **Shared test settings**: the single place that holds service origins and the shared Mailpit helper.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-052**: From a machine with nothing running, one command brings the stack up, runs the tests and leaves no stack process behind; with the stack already up, the same command starts nothing and leaves it up.
- **SC-053**: The full suite passes 2 runs out of 2, in a row, with no retry.
- **SC-054**: 100% of smoke tests fail when the feature they cover is broken on purpose, each with a message that names the broken behaviour.
- **SC-055**: 0 fixed sleeps and 0 service addresses defined outside the shared settings remain in the suite.
- **SC-056**: Stack start, smoke run and full run (two workers) times are measured and reported, so #167 can size the pull-request job (target under 15 minutes) and the nightly run (target under 30 minutes).

## Assumptions

- Docker Desktop (or a Docker engine on Linux), the .NET 10 SDK and Node 24 are installed, as for any local run; the one-command run does not install them.
- The stack's ports are fixed by the existing launch settings and AppHost (PWA :4200, API :5121 on the `http` profile, Keycloak :8081, Mailpit :8025); the run reads them as defaults and allows overrides only for the test side.
- Today's E2E scenarios stay as they are; only their plumbing (origins, Mailpit polling, sleeps, tags) changes, apart from the new two-organizer journey and the a11y split.
- The two-organizer journey backfills existing behaviour (FR-050 owner-scoped dashboard; out-of-scope resources answer `404`); it creates the second organizer through the existing Keycloak admin test helper and removes it afterwards.
- CI wiring, nightly scheduling and the flaky/quarantine policy are #167; hook protection of the specs is #168.

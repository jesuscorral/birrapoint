# Feature Specification: E2E gate on pull requests and a nightly full suite

**Feature Branch**: `feature/167-e2e-ci-gate`

**Created**: 2026-12-21

**Status**: Approved

**Input**: GitHub issue #167, "ci(e2e): E2E gate on pull requests and a nightly full suite". The E2E/axe suite is the only suite outside CI, so invariant 8 (WCAG 2.1 AA on judge flows, axe checks gate merges) is not enforced. The smoke journeys must gate every PR, main push and release, and the full suite must run nightly. Depends on #166 (one-command run `npm run e2e:stack`, smoke subset `@smoke`, green baseline). No production code or Terraform changes.

**Baseline**: `specs/001-birrapoint-mvp/` and the later feature specs up to `specs/166-e2e-one-command-run/` (last ids User Story 38, FR-157, SC-056). Ids in this spec continue that sequence. They describe how the pipeline runs the end-to-end suite, not product behaviour: no product requirement is added or changed.

## Clarifications

### Session 2026-12-21

- Q: In CI the stack's JavaScript resource runs its own `npm install` after the pipeline's `npm ci --ignore-scripts`. That costs time and runs dependency install scripts. May the AppHost change? → A: Yes, CI only. When it runs in CI, the AppHost does not reinstall the web app's packages, or installs them with scripts disabled. Local behaviour stays as it is. The AppHost is local and CI tooling and is never deployed (FR-163).
- Q: Review findings left on PR #175 (weakened assertions in us1, us4/us14, us7, and script hardening)? → A: Separate issue #176, delivered after this one. This feature only verifies the Linux stop path of the one-command run, because CI runs it on Linux.
- Q: How is a nightly failure noticed? → A: GitHub's default failed-run notification plus the workflow status. No issue automation, no extra permissions.

## User Scenarios & Testing *(mandatory)*

Actors: developers and coding agents who open pull requests, the maintainer who merges and releases, and the CI pipeline. Organizers, judges and participants see no change.

### User Story 39 - Smoke journeys gate every pull request, main push and release (Priority: P1)

Every pull request and every push to main runs the smoke subset against a real stack started on the runner. The job runs in parallel with the existing quality gates, and images are built only when both pass. A release runs the same smoke on the exact commit being released before its images are built.

**Why this priority**: Without it, a change that breaks a critical journey or judge-route accessibility reaches main and a release unnoticed, so invariant 8 is not enforced.

**Independent Test**: Open a PR that changes code, and check that an E2E smoke job runs next to `gates` and that `images` waits for both. Break a smoke journey on a throwaway branch and check that the job fails and uploads the report, JUnit, traces and AppHost log.

**Acceptance Scenarios**:

1. **Given** a PR to main that changes code, **When** CI runs, **Then** the smoke subset runs against a stack started on the runner, in parallel with `gates`, and the PR shows its result.
2. **Given** a push to main, **When** CI runs, **Then** `images` starts only after both `gates` and the smoke job pass.
3. **Given** a release dispatch, **When** the pipeline runs, **Then** the smoke subset runs on the resolved release commit and the release images wait for it.
4. **Given** a smoke failure, **When** the job ends, **Then** the HTML report, the JUnit file, the traces and the AppHost log are uploaded as artifacts.
5. **Given** a docs-only PR (only `*.md` or `version.txt`), **When** it is opened, **Then** CI does not run, as today.

### User Story 40 - The full suite runs nightly (Priority: P2)

Every night, and on manual dispatch, the full suite (every test, including the full accessibility sweep) runs against main. It is split across parallel machines only if the measured time needs it.

**Why this priority**: The smoke subset leaves most journeys out of the PR gate. A nightly full run catches their regressions within a day.

**Independent Test**: Dispatch the nightly workflow on main and check that it runs every test, fails on any flaky test and finishes within the time target.

**Acceptance Scenarios**:

1. **Given** the schedule or a manual dispatch, **When** the nightly runs, **Then** every non-quarantined test runs on main with flaky tests counted as failures.
2. **Given** quarantined tests, **When** the nightly runs, **Then** they also run and their results are reported, but they do not decide the nightly result.
3. **Given** the nightly is sharded, **When** the shards finish, **Then** one merged HTML report is uploaded.

### User Story 41 - Flaky tests fail the run, and quarantine is explicit (Priority: P2)

A test that passes only on retry fails the run. A test that must be taken out of the gate is tagged `@quarantine`, and an open issue names it. The test is then excluded from the PR gate but still runs nightly.

**Why this priority**: A gate that tolerates flakiness stops being trusted. Quarantine without an issue becomes permanent.

**Independent Test**: Read the policy in `ci-setup.md`. Tag a test `@quarantine` on a throwaway branch and check that it is excluded from the PR smoke run and listed in the nightly.

**Acceptance Scenarios**:

1. **Given** a test that fails and then passes on retry, **When** CI runs, **Then** the run fails.
2. **Given** a test tagged `@quarantine`, **When** the PR smoke runs, **Then** that test does not run.
3. **Given** the quarantine policy, **When** a test is quarantined, **Then** an open issue names the test, and the test itself carries no issue number.

### Edge Cases

- **Fork PRs**: no secrets, so the job pulls images anonymously and must still work.
- **Docker Hub rate limits**: when the read-only Docker Hub secret is available, the job logs in before the stack pulls `postgres:16` and Mailpit. Keycloak comes from quay.io.
- **Stack never ready on the runner**: the job fails with the one-command run's readiness message and uploads the AppHost log.
- **A newer push to the same PR**: cancels the older E2E run. Main runs do not cancel each other, as with the rest of CI.
- **Runner cancel or timeout**: the one-command run stops the stack. The Linux stop path is checked here for the first time.
- **Quarantined test that is also @smoke**: excluded from the gate, so the journey loses PR coverage until the issue is fixed. This is visible in the policy and in the issue.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-158**: A reusable workflow `.github/workflows/e2e.yml` (`workflow_call`) MUST take the inputs `ref` (commit to test), `grep` (tag filter, empty for the full suite) and `shards` (default 1). It MAY also take `grep-invert` (default `@quarantine`) and `allow-failure` (default false), which the nightly needs (FR-162, FR-165). It MUST:
  - check out `ref`;
  - set up .NET from `global.json` and Node 24;
  - run `npm ci --ignore-scripts` and `npx playwright install --with-deps chromium`;
  - run the suite through the one-command run (`npm run e2e:stack`), which starts the AppHost in the background, waits for readiness and stops it.

  On failure it MUST upload the HTML report, the JUnit file, the traces and the AppHost log.
- **FR-159**: The E2E workflows MUST follow the conventions of the existing workflows:
  - actions pinned by full commit SHA with a version comment;
  - `persist-credentials: false`;
  - `timeout-minutes` on every job;
  - a `concurrency` group;
  - `permissions: contents: read`.

  actionlint (`workflows.yml`) MUST pass.
- **FR-160**: `ci.yml` MUST call the reusable workflow with the smoke filter on every PR and every main push, in parallel with `gates`. `images` MUST need both. The existing path filters stay, so docs-only changes run nothing.
- **FR-161**: `release.yml` MUST run the same smoke on the resolved release commit. The release images MUST need it.
- **FR-162**: A new `e2e-nightly.yml` (schedule + `workflow_dispatch`) MUST run the full suite on main with flaky tests counted as failures. It MUST be sharded (blob reporter, then merge-reports into one HTML report) only if a measured unsharded run does not meet SC-058. Quarantined tests run in the nightly too, in a step or job whose result does not decide the nightly.
- **FR-163**: When the AppHost runs in CI, it MUST NOT run a second package install that executes dependency install scripts. Locally its behaviour MUST stay as it is. No other AppHost, production code or Terraform change.
- **FR-164**: When the read-only Docker Hub secret is available, the E2E job MUST log in to Docker Hub before the stack starts, as the deploy workflows do. Without it, for example on fork PRs, it MUST pull anonymously.
- **FR-165**: The PR and main smoke run MUST exclude tests tagged `@quarantine`.
- **FR-166**: The flaky and quarantine policy MUST be written in `Docs/deployment/ci-setup.md`:
  - a flaky test fails the run;
  - quarantine means the `@quarantine` tag plus an open issue naming the test (never the issue number in the test);
  - quarantined tests are excluded from the PR gate and kept nightly.

  The same page MUST describe how the smoke job becomes a required check and its caveat: docs-only PRs never produce the check, because of the path filters.
- **FR-167**: Docs MUST be updated in the same change:
  - a new ADR "E2E suite as a CI gate";
  - `Docs/deployment/ci-setup.md`;
  - `Docs/arquitectura_viva.md`: drop the "E2E not in CI" debt and update the testing table with the measured CI times;
  - `CLAUDE.md` Commands.

### Key Entities

- **E2E smoke job**: the reusable workflow called with the smoke filter. It is the new PR, main and release gate.
- **Nightly full run**: the scheduled full suite on main.
- **Quarantine**: the `@quarantine` tag plus its open issue.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-057**: The PR smoke job finishes in under 15 minutes on a standard GitHub-hosted runner, measured on this feature's own PR.
- **SC-058**: The nightly full run finishes in under 30 minutes, measured on a manual dispatch after merge.
- **SC-059**: On this feature's PR, the E2E smoke job runs, passes and stops the stack cleanly on Linux. `images` waits for both `gates` and the smoke job.
- **SC-060**: A deliberately broken smoke journey on a throwaway branch fails the job and uploads the report, JUnit, traces and AppHost log.

## Assumptions

- The repository is public and uses standard `ubuntu-latest` runners with Docker. The AppHost starts the same containers as locally. Persistent containers are harmless on a fresh runner.
- CI runs with Playwright's CI settings from #166: `failOnFlakyTests`, one retry, and list, HTML and JUnit reporters. The number of workers is set for CI, starting at 2 as measured locally, and is tuned only if SC-057 needs it.
- Nightly schedule: once a day at 03:00 UTC on main. GitHub's default notification reports failures.
- `main` is not protected today. Making the smoke job a required check is a human setting, described in `ci-setup.md`.
- The nightly can only be dispatched after this feature is merged, because `workflow_dispatch` runs on the default branch. SC-058 is therefore measured after merge, and if it is missed, sharding is a follow-up change.
- The leftover review findings from PR #175 are #176, out of scope here.

# Implementation Plan: E2E gate on pull requests and a nightly full suite

**Branch**: `feature/167-e2e-ci-gate` | **Spec**: [spec.md](spec.md) | **Research**: [research.md](research.md)

## Summary

The pipeline runs the E2E suite through #166's one-command run. A reusable `e2e.yml` is called with the smoke filter from `ci.yml` (PR and main, in parallel with `gates`; `images` needs both) and from `release.yml` (the release SHA). A new `e2e-nightly.yml` runs the full suite, with quarantined tests in a job that does not decide the result. One dev-only AppHost line skips Aspire's second npm install in CI. Docs: a new ADR, `ci-setup.md`, the living doc and CLAUDE.md.

## Constitution Check

| Principle | Status |
|---|---|
| I Spec-driven | Spec approved 2026-12-21; ids US39–US41, FR-158–FR-167, SC-057–SC-060 |
| II TDD | Script change test-first (node:test); workflows checked by actionlint, then by their real run on the PR (SC-059) |
| V No micro-deps | No new package; actions pinned by SHA, reusing the existing pins |
| VIII Accessibility | Enforced: the judge-route axe test is in the smoke gate |
| Security | `permissions: contents: read`; `persist-credentials: false`; read-only Docker Hub token only when present; no secrets on fork PRs; `--ignore-scripts` kept effective (FR-163) |
| No production change | Only `AppHost.cs` (local/CI tooling, never deployed), approved at clarify |

## Approach

1. **Script** (`src/Birrapoint.Web/scripts/e2e-stack.mjs`): `--smoke` adds `--grep-invert @quarantine`. Test first in `e2e-stack.test.mjs`.
2. **AppHost** (`src/Aspire/BirraPoint.AppHost/AppHost.cs`): `frontend` calls `.WithNpm(install: false)` when configuration `CI` is `true` (R-1), with a comment citing FR-163.
3. **`.github/workflows/e2e.yml`** (new, `workflow_call`):
   - **Inputs**: `ref`, `grep`, `grep-invert` (default `@quarantine`), `shards` (1), `allow-failure` (false).
   - **Secrets**: optional `DOCKERHUB_USERNAME` and `DOCKERHUB_READ_TOKEN`.
   - **Job `e2e`**: matrix over the shard index; `timeout-minutes` 30.
   - **Steps**:
     - checkout `ref` (no credentials);
     - setup-dotnet (`global.json`), setup-node 24 with npm cache;
     - Docker Hub login when the token is set;
     - `npm ci --ignore-scripts`, `npx playwright install --with-deps chromium`;
     - `npm run e2e:stack -- --workers=2 [--grep] [--grep-invert] [--shard i/n --reporter blob]`, with `continue-on-error: allow-failure`;
     - on `failure()`, upload the HTML report, JUnit, traces and `e2e-logs/apphost.log`.
   - **Merge job**: only when `shards > 1`; merge-reports into HTML and uploads it (R-5).
   - **Conventions**: env `DOTNET_NOLOGO`/telemetry off, as in `quality-gates.yml`.
4. **`ci.yml`**: new job `e2e` (`uses: ./.github/workflows/e2e.yml`, `ref: github.sha`, `grep: '@smoke'`, `secrets: inherit`). `images` needs `[gates, e2e]`. Update the header comment.
5. **`release.yml`**: new job `e2e` (needs `prepare`, ref = the release SHA, smoke). `images` needs `[prepare, gates, e2e]`. Update the header job list.
6. **`.github/workflows/e2e-nightly.yml`** (new):
   - **Triggers**: `schedule: '0 3 * * *'`, `workflow_dispatch`.
   - **Concurrency**: `e2e-nightly`, not cancelling.
   - **Job `full`**: `ref: github.sha`, `grep: ''`.
   - **Job `quarantine`**: `grep: '@quarantine'`, `grep-invert: ''`, `allow-failure: true`. Skips when no test matches (R-4).
7. **Docs** (docs-keeper):
   - ADR `Docs/adrs/NNNN-e2e-suite-as-a-ci-gate.md`;
   - `Docs/deployment/ci-setup.md`: the E2E jobs, the flaky and quarantine policy, how to make the check required and the docs-only caveat, the Docker Hub secrets;
   - `Docs/arquitectura_viva.md`: drop "E2E not in CI", add the measured CI times;
   - `CLAUDE.md` Commands (the nightly dispatch);
   - specs/166 `quickstart.md` scenario 7 if it drifts.

## Test strategy

- `npm run test:scripts`: the new `--smoke` case fails first, then passes.
- actionlint locally if it is installed, otherwise through `workflows.yml` on the PR (FR-159).
- `dotnet build src/Aspire/BirraPoint.AppHost`, plus one local `npm run e2e:smoke` with `CI` unset to show local behaviour is unchanged.
- On the PR:
  - the `e2e / e2e` smoke job is green, under 15 min (SC-057), and the stack stops cleanly on Linux (SC-059);
  - `images` waits for both.
- **SC-060**: on a throwaway branch with a deliberately broken smoke journey, the job fails and uploads the artifacts. This needs a throwaway draft PR, so I ask the user first.
- **SC-058**: measured by dispatching the nightly after merge (R-5).

## Owning agents

| Part | Agent |
|---|---|
| Script + its test (1) | qa-engineer |
| AppHost line (2) | backend-engineer |
| Workflows (3–6) | infra-engineer |
| Docs (7) | docs-keeper |

## Files

- **Modify**: `src/Birrapoint.Web/scripts/e2e-stack.mjs`, `e2e-stack.test.mjs`, `src/Aspire/BirraPoint.AppHost/AppHost.cs`, `.github/workflows/ci.yml`, `.github/workflows/release.yml`, `Docs/deployment/ci-setup.md`, `Docs/arquitectura_viva.md`, `CLAUDE.md`.
- **Create**: `.github/workflows/e2e.yml`, `.github/workflows/e2e-nightly.yml`, `Docs/adrs/NNNN-e2e-suite-as-a-ci-gate.md`.

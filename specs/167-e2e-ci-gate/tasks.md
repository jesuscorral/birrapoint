# Tasks: E2E gate on pull requests and a nightly full suite

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **Research**: [research.md](research.md)

## Phase 1: Script and AppHost

- [X] T001 [US41] Test first in `src/Birrapoint.Web/scripts/e2e-stack.test.mjs`: `parseArgs(['--smoke', ...])` yields `--grep @smoke --grep-invert @quarantine` before the passed args. Verify it fails (FR-165)
- [X] T002 [US41] `scripts/e2e-stack.mjs`: `--smoke` adds `--grep-invert @quarantine`, and the header usage is updated. T001 green, `npm run test:scripts` green (FR-165)
- [X] T003 [P] [US39] `src/Aspire/BirraPoint.AppHost/AppHost.cs`: `frontend` calls `.WithNpm(install: false)` when configuration `CI` is `true`, with a comment citing FR-163. `dotnet build src/Aspire/BirraPoint.AppHost` green (FR-163, research R-1)

## Phase 2: Workflows

- [X] T004 [US39] `.github/workflows/e2e.yml` (new, `workflow_call`) as in plan step 3: inputs, optional Docker Hub secrets, shard matrix, `continue-on-error` from `allow-failure`, artifacts on failure, merge job when `shards > 1`. Paths and blob/merge-reports checked with Context7 (FR-158, FR-159, FR-164, research R-2–R-6)
- [X] T005 [US39] `.github/workflows/ci.yml`: job `e2e` (smoke, `secrets: inherit`) in parallel with `gates`; `images` needs `[gates, e2e]`; header comment updated (FR-160)
- [X] T006 [US39] `.github/workflows/release.yml`: job `e2e` on the release SHA; `images` needs `[prepare, gates, e2e]`; header job list updated (FR-161)
- [X] T007 [US40] `.github/workflows/e2e-nightly.yml` (new): schedule `0 3 * * *` + `workflow_dispatch`, a non-cancelling `concurrency`, job `full` and job `quarantine` (`allow-failure`, skipped when no test matches) (FR-162, research R-4)
- [X] T008 actionlint over `.github/workflows/` (local binary if available, otherwise through `workflows.yml` on the PR); `bash .github/scripts/check-no-task-ids.sh` green (FR-159)

## Phase 3: Verification

- [X] T009 Local: `npm run e2e:smoke` with `CI` unset, to show local behaviour is unchanged (the AppHost still installs). Record the time (FR-163)
- [X] T010 [US39] On the PR: the E2E smoke job is green and under 15 min, the stack stops cleanly on Linux (AppHost log, no leftover process), and `images` waits for both. Record the job time (SC-057, SC-059)
- [X] T011 [US39] Throwaway branch with a deliberately broken smoke journey and a draft PR, after asking the user first: the job fails and uploads the report, JUnit, traces and AppHost log. Then close the PR and delete the branch (SC-060)

## Phase 4: Docs

- [X] T012 [P] ADR `Docs/adrs/NNNN-e2e-suite-as-a-ci-gate.md` (template.md) (FR-167)
- [X] T013 [P] `Docs/deployment/ci-setup.md`: the E2E jobs, the flaky and quarantine policy, the required-check how-to with the docs-only caveat, the Docker Hub secrets used (FR-166, FR-167)
- [X] T014 [P] `Docs/arquitectura_viva.md` (drop "E2E not in CI", add the CI times from T010), `CLAUDE.md` Commands (nightly dispatch), specs/166 `quickstart.md` scenario 7 if it drifts (FR-167)

## Phase 5: After merge

- [ ] T015 [US40] Dispatch `e2e-nightly.yml` on main and record its time. If it takes 30 min or more, propose sharding to the user as a follow-up (SC-058, research R-5)

## Dependencies

T001 → T002. T003 is independent. T004 → T005, T006, T007 → T008. T009 needs T002 and T003. T010 needs every code task and the push. T011 needs T010. T014's CI times need T010.

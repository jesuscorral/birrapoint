# Implementation Plan: One-command E2E run, smoke journeys and a green baseline

**Branch**: `feature/166-e2e-one-command-run` | **Date**: 2026-12-20 | **Spec**: [spec.md](spec.md)
**Input**: Feature specification from `specs/166-e2e-one-command-run/spec.md` (US36–US38, FR-146–FR-157, SC-052–SC-056)

## Summary

Make the Playwright + axe suite a check anyone (agent, developer, CI in #167) can run with one
command: a plain Node script starts the Aspire AppHost when nothing answers on :4200, waits for the
four services, runs Playwright and stops only what it started. The suite gets one settings module, one
Mailpit helper, no fixed sleeps, a CI-ready config, `@smoke` tags on the approved journeys, a split
a11y sweep (judge routes smoke; full sweep plus `/select-role`) and one new two-organizer isolation
spec. The baseline is the full suite green twice in a row; each smoke test is mutation-checked by hand.

## Technical Context

**Language/Version**: TypeScript (Playwright specs), plain Node 24 ESM (`.mjs`) for the script
**Primary Dependencies**: `@playwright/test` 1.61.1, `@axe-core/playwright` 4.12 (existing); Node built-ins only (`child_process`, `fetch`, `node:test`)
**Storage**: N/A (the suite runs against the local stack: Postgres, Keycloak, Mailpit via Aspire)
**Testing**: `node --test scripts/` for the script's pure parts; Playwright for the suite itself
**Target Platform**: Windows 11 (local) and Ubuntu (GitHub runner, #167)
**Project Type**: test tooling inside `src/Birrapoint.Web`
**Performance Goals**: measure stack start, smoke run, full run with `workers=2` (FR-157); #167 targets PR job < 15 min, nightly < 30 min
**Constraints**: no new dependency (Principle V); no production code, AppHost (except FR-156 fallback) or Terraform change; accessible names and ids unchanged
**Scale/Scope**: 15 spec files + a11y sweep (~5,900 lines), 3 support helpers, 1 new spec, 1 new script

## Constitution Check

| Principle | Status |
|---|---|
| I Spec-driven | Spec approved (Stop 1, 2026-12-20); plan + tasks before code. |
| II Modular monolith | Not touched (no `src/Modules` change). |
| III Test-first | Script: `node:test` tests written first and seen failing, then the script. Suite: the existing specs are the tests; each smoke test, and the new J5 spec (which backfills existing behaviour, so it cannot start red), is proven able to fail by the FR-155 mutation check. |
| IV Simplicity | One script, one settings module, one Mailpit helper; no framework. |
| V Dependencies | None added; `tree-kill`/`wait-on` rejected (research R-3, R-4). |
| VI Contracts | No endpoint/event change; no `contracts/` edit. |
| VII Security | Uses existing local-dev placeholders only (realm client secret already committed for local); no secret added; no log of credentials. |
| VIII Accessibility | Judge-route axe test becomes part of smoke (PR gate in #167); full sweep gains `/select-role`. |
| IX Performance | Times measured and reported; no budget change. |
| X Docs | `quickstart.md` (run commands), `arquitectura_viva.md` testing table, `CLAUDE.md` Commands (`e2e:stack`, `e2e:smoke`), qa-engineer notes; no ADR (tooling, no architectural decision — the CI gate ADR comes with #167). |

Gate: pass.

## Approach

1. **Script `scripts/e2e-stack.mjs`** (FR-146–FR-148; research R-1–R-4, R-7)
   - Parse args: everything after `--` goes to `playwright test -c e2e`; `--smoke` (used by
     `e2e:smoke`) adds `--grep @smoke`.
   - Probe `BASE_URL`. If it answers: external stack. Else spawn `dotnet run --project
     ../Aspire/BirraPoint.AppHost --launch-profile http` (cwd repo root) with
     `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true`, stdout+stderr to `e2e-logs/apphost.log`
     (path overridable with `E2E_STACK_LOG`), timestamp the start.
   - Wait for the four readiness URLs (R-3); on timeout print which ones never answered and the log
     path, stop, exit 1. Print the measured stack-ready time.
   - Run Playwright via `npx playwright test -c e2e …` (inherits stdio), propagate the exit code.
   - Stop (R-4) in `finally` and on `SIGINT`/`SIGTERM`; only if this run started the AppHost.
   - Pure helpers exported for `node:test`: `parseArgs`, `stopCommand(platform, pid)`,
     `summarizeReadiness(results)`, `DEFAULTS`.
2. **package.json**: `"e2e:stack": "node scripts/e2e-stack.mjs"`, `"e2e:smoke": "node
   scripts/e2e-stack.mjs --smoke"`, `"test:scripts": "node --test scripts/"`. `e2e` unchanged.
3. **`e2e/playwright.config.ts`** (FR-149; R-5): drop `webServer`; `baseURL` from `env.ts`; CI block.
4. **`e2e/support/env.ts`** (FR-150) and **`e2e/support/mailpit.ts`** (FR-151; R-6); replace the
   constants in 11 specs, `auth.ts`, `keycloak-admin.ts`; remove the three fixed sleeps.
5. **Baseline** (FR-152): run full suite through `e2e:stack`; triage every failure as test vs app and
   **stop and ask** before changing either; app bugs become issues. Repeat until 2 consecutive green.
6. **Tags + a11y split** (FR-153, FR-154): `{ tag: '@smoke' }` on the 9 approved tests; split
   `a11y/routes.a11y.spec.ts` into a judge-routes test (`@smoke`) and the full sweep (+ `/select-role`),
   sharing the setup helper within the file.
7. **J5 `e2e/us13-organizer-isolation.spec.ts`** (FR-153): create organizer B via a new
   `createOrganizerUser` in `keycloak-admin.ts` (same pattern as `createJudgeUser`, role
   `ORGANIZER`), organizer A creates a competition, B logs in: dashboard does not list it; B opens
   `/organizer/competitions/<id>`: A's competition name and data never render (no UI change: the spec asserts absence, not a new not-found screen) and the API answers `404` for
   `GET /api/v1/competitions/<id>` with B's token (captured as us8/us11 do; `captureBearerToken` moves to `support/` instead of a third copy). Delete B afterwards. Header comment states it backfills
   FR-050 and the out-of-scope `404` rule.
8. **Mutation check** (FR-155): per smoke test, a local uncommitted break (in `src/` or the realm
   state), run that test, capture the failure message, `git checkout -- <file>`, report.
9. **Timings** (FR-157): stack cold start, warm start, `e2e:smoke`, full run `--workers=2`.

## Test strategy

- `scripts/e2e-stack.test.mjs` (`node:test`): written first, seen failing (module missing), then the
  script. Covers argument pass-through and smoke grep, stop command per platform (`taskkill … /T /F`
  vs negative-pid group signal), readiness summary naming missing services, `DEFAULTS` equal to
  `env.ts` defaults (parsed as text).
- Script behaviour (start/reuse/stop/timeout/interrupt) verified by running it — quickstart scenarios 1–4.
- Suite: full run twice green (SC-053); smoke run shows exactly the 10 tagged tests (`--list`);
  mutation check per smoke test (SC-054); grep for `waitForTimeout` and `localhost:` outside `env.ts`
  returns nothing (SC-055).
- Gates: `npm run lint`, `npm run format:check`, `npx tsc -p e2e` if present (else Playwright's own
  type check on load), `node --test scripts/`, Jest untouched. No backend change.

## Owning agents

- **qa-engineer**: everything under `src/Birrapoint.Web/e2e/**`, `src/Birrapoint.Web/scripts/e2e-stack*.mjs`,
  `package.json` scripts, baseline runs, mutation checks, timings.
- **docs-keeper**: `quickstart.md` (001 baseline: how to run), `arquitectura_viva.md`, `CLAUDE.md`
  Commands, `.claude/agents/qa-engineer.md` run command (the contract wording is #168).
- Main session: orchestration, triage questions to the user, commits, PR.
- backend-/frontend-/infra-engineer: none (FR-156). If a fallback AppHost health check is needed,
  backend-engineer, after asking the user.

## Project Structure

### Documentation (this feature)

```text
specs/166-e2e-one-command-run/
├── spec.md
├── plan.md
├── research.md
├── quickstart.md
├── tasks.md
└── checklists/requirements.md
```

No `data-model.md` or `contracts/` (no entity, endpoint or event change).

### Source Code

```text
src/Birrapoint.Web/
├── package.json                      # + e2e:stack, e2e:smoke, test:scripts
├── scripts/
│   ├── e2e-stack.mjs                 # new
│   └── e2e-stack.test.mjs            # new (node:test)
└── e2e/
    ├── playwright.config.ts          # no webServer, env.ts, CI block
    ├── support/
    │   ├── env.ts                    # new
    │   ├── mailpit.ts                # new
    │   ├── auth.ts                   # uses env.ts
    │   └── keycloak-admin.ts         # uses env.ts, + createOrganizerUser
    ├── a11y/routes.a11y.spec.ts      # split: judge routes @smoke, full sweep + /select-role
    ├── us13-organizer-isolation.spec.ts   # new (J5)
    └── us*.spec.ts                   # env.ts, mailpit.ts, no sleeps, @smoke on approved tests
```

## Complexity Tracking

None.

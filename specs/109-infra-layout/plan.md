# Implementation Plan: Infrastructure by cloud, environment and module; deployment docs under Docs/

**Branch**: `feature/109-infra-layout` | **Date**: 2026-12-02 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/109-infra-layout/spec.md` (US28–US30, FR-113–FR-121, SC-035–SC-039). Issue #109.

## Summary

Split each cloud's flat Terraform root (`infra/<cloud>/terraform/*.tf`, Azure 987 lines, AWS 1,441 lines) into one
environment root (`infra/<cloud>/environments/prod/`) that composes cloud modules (`infra/<cloud>/modules/<x>/`) and a
shared Neon module (`infra/shared/modules/neon/`); move teardown scripts to `infra/<cloud>/scripts/`, the perf script to
`tests/perf/`, and every Markdown file out of `infra/` into `Docs/deployment/` and `Docs/design/`. Nothing deployed
changes: a plan-equivalence check (R-109-01) compares the old and new plans with mocked providers, and every existing
`terraform test` assertion is kept, split between module suites and the environment's wiring suite. Delivered in three
sequential PRs (FR-121): Azure + shared Neon + ADR, then AWS, then docs and reference clean-up.

## Technical Context

**Language/Version**: Terraform 1.14.3 (CI pin; `required_version >= 1.9`), HCL; PowerShell 7 + Pester 5 (teardown); Bash (CI scripts); Node 24 (comparison helper, no dependencies)

**Primary Dependencies**: providers unchanged — `hashicorp/azurerm ~> 4.0`, `hashicorp/aws ~> 6.0`, `kislerdm/neon ~> 0.18`, `hashicorp/random ~> 3.6`, `hashicorp/time ~> 0.13`; HCP Terraform `cloud {}` backend (Local execution mode)

**Storage**: N/A (remote state in HCP Terraform; workspaces empty, never applied)

**Testing**: `terraform test` with `mock_provider` (plan-level), `terraform validate`, `terraform fmt -check`; Pester teardown tests; plan-equivalence check (R-109-01)

**Target Platform**: Azure Container Apps + Key Vault + Dapr; AWS ECS Fargate + ALB + CloudFront + Secrets Manager; Neon Postgres

**Project Type**: infrastructure-as-code restructuring + documentation move

**Performance Goals**: N/A (no runtime change)

**Constraints**: 0 resource/attribute differences per cloud (SC-035); 100% of assertions kept (Azure 23 runs, AWS 45 runs; SC-036); no provider version change; no `moved {}` (no state); no agent applies to a cloud account

**Scale/Scope**: 2 clouds × 1 environment; 3 Azure modules, 6 AWS modules, 1 shared module; ~1,100 lines of tests split; 9 Markdown files moved or merged; ~40 files with path references

## Constitution Check

| Gate | Status |
|---|---|
| Spec-driven (approved spec, plan, tasks before code) | Pass — spec approved 2026-12-02 |
| Stack pinned (Terraform → ACA / ECS, Key Vault / Secrets Manager + Dapr, Neon, HCP state) | Pass — no tool, provider or version added or changed; no amendment |
| TDD (tests first, failing) | Pass — module and environment suites are written (assertions moved) before the modules exist and fail on `init`/missing module; the equivalence baseline is captured before the first move |
| Security (secrets via Key Vault / Secrets Manager + Dapr, never baked) | Pass — secret wiring, RBAC waits and Dapr scopes keep identical attributes (SC-035); the example `tfvars` with placeholders is removed and docs explain git-ignored `terraform.tfvars` / `TF_VAR_*` |
| Contract-first | N/A — no endpoint, event or entity; living contracts untouched (no `data-model.md` or `contracts/` for this feature) |
| Docs in English, same change | Pass — Spanish theme READMEs translated; ADR + living doc + CLAUDE.md in the PRs that change them |
| No issue/task ids under `infra/`, `.github/`, `tests/` | Pass — comments cite FR-/ADR or the reason; `check-no-task-ids.sh` is a gate |

Post-design re-check: unchanged (no new dependency; the comparison helper is a throw-away Node script with no packages, kept under `specs/109-infra-layout/scripts/`).

## Project Structure

### Documentation (this feature)

```text
specs/109-infra-layout/
├── spec.md, plan.md, research.md, quickstart.md, tasks.md
├── checklists/requirements.md
├── baseline/            # captured plans of the old roots (azure-plan.txt, aws-plan.txt) + assertion counts
└── scripts/compare-plans.mjs
```

### Source code (target, after PR 3)

```text
infra/
├── azure/
│   ├── environments/prod/   main.tf (locals: names, urls, images; random_password; module calls)
│   │                        variables.tf (all current variables + validations), outputs.tf (same outputs)
│   │                        providers.tf, versions.tf (required_version + required_providers), backend.tf (cloud {})
│   │                        prod.tfvars, .terraform.lock.hcl, tests/plan.tftest.hcl, tests/equivalence.tftest.hcl
│   ├── modules/platform/      resource group, Log Analytics, Container Apps environment
│   ├── modules/key-vault/     vault, officer RBAC + wait, app secrets, app RBAC + wait, Dapr secret store component
│   ├── modules/container-app/ one app; optional dapr, probes, ingress visibility; used 3x (api, keycloak, web) + tests/
│   └── scripts/               teardown.ps1, Teardown.psm1, tests/ (Pester)
├── aws/
│   ├── environments/prod/   same file set as Azure
│   ├── modules/network/       VPC, subnets, routes, security groups + rules, CloudFront prefix list
│   ├── modules/alb/           load balancer, target groups, listener + rules
│   ├── modules/cloudfront/    distributions (web, keycloak), cache/origin data sources, security headers policy
│   ├── modules/ecs-cluster/   cluster, log groups, Cloud Map namespace + api service
│   ├── modules/ecs-service/   one task definition + service (optional Dapr sidecars, service discovery, target group); used 3x + tests/
│   ├── modules/secrets/       Secrets Manager secrets + versions, execution and task roles/policies
│   └── scripts/               teardown.ps1, Teardown.psm1, tests/ (Pester)
├── shared/modules/neon/     Neon project, Keycloak role + database, connection strings as outputs (+ tests/)
└── keycloak/                unchanged location; no README files
tests/perf/api-budgets.js    (from infra/perf/)
Docs/deployment/{azure,aws,ci-setup,keycloak-admin}.md
Docs/design/keycloak-theme.md
Docs/adrs/0046-infrastructure-layout-environments-modules.md
```

**Structure Decision**: the layout fixed by the issue and FR-113. Cross-module wiring rules, the generic app modules'
shape and the test split are in [research.md](./research.md) (R-109-02 … R-109-06).

## Delivery (FR-121, three sequential PRs)

| PR | Scope | Closes |
|---|---|---|
| 1 | spec/plan/tasks; equivalence baseline + helper (both clouds); `infra/shared/modules/neon`; Azure environment root + 3 modules + split tests; Azure teardown → `scripts/`; `infra.yml` (Azure env + module jobs, AWS unchanged); references to moved Azure paths (CLAUDE.md, settings allow rules, guard test, agent, deploy-azure.yml, `.gitignore`, CI scripts, runbooks/READMEs still under `infra/`); ADR-0046 | — (Refs #109) |
| 2 | AWS environment root + 6 modules (+ shared Neon) + split tests; AWS teardown → `scripts/`; `infra.yml` AWS jobs; `deploy-aws.yml`; references to moved AWS paths | — (Refs #109) |
| 3 | Docs merged/moved into `Docs/deployment/` and `Docs/design/`; `tfvars.example` removed; `infra/perf` → `tests/perf`; ADR notes (0016/0022/0023/0026/0036); README, quickstart, research, living doc; repository search for old paths = 0 | Closes #109 |

Inside each PR, pure `git mv` commits come before content changes (FR-121).

## Test strategy

1. **Baseline first** (PR 1, before any move): add `equivalence.tftest.hcl` (mock providers, fixed variables, one
   `command = plan` run) to each old root, run `terraform test -verbose`, store the normalized plan in
   `specs/109-infra-layout/baseline/<cloud>-plan.txt`; count `run` blocks and `assert` blocks per cloud.
2. **Tests before modules**: write each module's `tests/*.tftest.hcl` with the assertions that belong to it (R-109-05)
   and the environment's `tests/plan.tftest.hcl` with wiring and validations; run them → they fail (module missing).
3. **Implement** the module/root; suites go green.
4. **Equivalence**: the same `equivalence.tftest.hcl` in the new environment root; `compare-plans.mjs` strips
   `module.<x>.` prefixes and instance keys introduced by modules, sorts, and diffs against the baseline → 0 lines.
5. **Assertion count**: script counts `assert {` blocks before/after per cloud → equal (SC-036).
6. `terraform fmt -check -recursive`, `validate` (env roots and modules), Pester from `scripts/tests`, Keycloak image
   scripts unchanged, `check-no-task-ids.sh`, `node .claude/hooks/guard.test.js`, `git grep` for old paths (PR 3: 0).
7. **Dev copy check** (SC-038, manual, not committed): copy `environments/prod` to a temp `dev`, change environment,
   `init -backend=false`, `validate`, `test` → green with no edit outside the copy.

## Owners

| Part | Agent |
|---|---|
| Terraform roots, modules, tests, teardown move, workflows, CI scripts, Keycloak image | infra-engineer |
| `tests/perf/` move + script header | qa-engineer |
| Docs merge/translation, ADR-0046, ADR notes, living doc, README/quickstart/research | docs-keeper |
| `.claude/settings.json` allow rules, `CLAUDE.md`, `guard.test.js`, `.claude/agents/infra-engineer.md`, orchestration, PRs | main session |

## Risks

- **Module dependency cycles** (Azure: apps wait for vault secrets while vault grants need app identities; AWS: services
  wait for secret versions, IAM policies, listener rules). Whole-module `depends_on` would create cycles; R-109-02 uses
  a dependency input referenced only in a `lifecycle.precondition`, which orders resources without changing attributes.
- **Generic app modules hide absent blocks** (Keycloak probes without interval/timeout, web without Dapr): `optional()`
  object attributes with `null` defaults and `dynamic` blocks reproduce exactly what the flat roots declare; the
  equivalence diff catches any default that leaks.
- **Env block order** (Azure `env` blocks, AWS `environment` lists) must keep today's order or set semantics; inputs
  are ordered lists (Azure) / maps converted the same way as today (AWS).
- **Test mocks in modules**: module suites need their own `mock_provider` blocks (copied from today's file, e.g. UUID
  defaults for `azurerm_client_config` and container-app identity).
- **Lock files**: module `init` creates `.terraform.lock.hcl` in module folders; they are git-ignored (only environment
  roots commit one, FR-115).
- **Reference drift between PRs**: each PR updates references to the paths it moves, including Markdown still under
  `infra/` until PR 3, so `main` is consistent after every merge.

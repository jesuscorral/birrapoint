# Tasks: Infrastructure by cloud, environment and module; deployment docs under Docs/

**Input**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [quickstart.md](./quickstart.md). Issue #109.
**Tests**: mandatory and first (constitution Principle III). The equivalence baseline is captured before any move; module
and environment suites are written before the code they test and verified failing. Today's assertions are never
weakened: only addresses (`module.<x>.…`) and inputs change (SC-036).

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- Task ids stay in this file, commits and the PR. They never go in `infra/`, `.github/`, `tests/` or `src/`; comments cite FR-/SC-/ADR or the reason.
- Paths: `AZ/` = `infra/azure/`, `AWS/` = `infra/aws/`, `SH/` = `infra/shared/modules/`, `S/` = `specs/109-infra-layout/`.
- **Commit rule (FR-121)**: pure `git mv` tasks marked **(move)** are one commit, before the commits that change content.
- Each phase is one PR, opened after the previous one merges. Every phase ends with its gate task.

## Phase 1 (PR 1): Baseline, shared Neon module, Azure environment root and modules, ADR

**Goal**: Azure lives in `AZ/environments/prod` + `AZ/modules/{platform,key-vault,container-app}` + `AZ/scripts`, Neon in `SH/neon`; plan identical; all Azure assertions kept; AWS untouched except that it is ready for its baseline.
**Independent test**: quickstart US29 for Azure (suites green, `compare-plans.mjs azure` = 0 differences); AWS suite still green in its old root.

### Baseline (before any move)

- [X] T001 [P] [US29] `AZ/terraform/tests/equivalence.tftest.hcl` and `AWS/terraform/tests/equivalence.tftest.hcl`: same `mock_provider` blocks and `variables` as `deploy.tftest.hcl`, plus `release_version = "1.2.3"` and every optional variable set (smtp username/password, neon org id) so every conditional resource is planned; one `run "equivalence" { command = plan }` (R-109-01)
- [X] T002 [US29] `S/scripts/compare-plans.mjs` (Node, no packages): `capture <cloud> <dir>` runs `terraform test -verbose -filter=tests/equivalence.tftest.hcl`, extracts resource blocks, strips `module.<name>.` prefixes and module instance keys, sorts blocks and attributes, writes `S/baseline/<cloud>-plan.txt`; `compare <cloud> <dir>` does the same and prints a unified diff + "N differences"; `count <cloud> <dir...>` counts `run` and `assert` blocks across `*.tftest.hcl` (R-109-01, R-109-05)
- [X] T003 [US29] Run `capture` for both old roots and `count` (expect Azure 23 runs / AWS 45 runs in `deploy.tftest.hcl`); commit `S/baseline/{azure,aws}-plan.txt` and `S/baseline/counts.txt`; self-check: `compare` of an old root against its own baseline = 0 differences

### Tests first

- [X] T004 [P] [US28] `SH/neon/tests/neon.tftest.hcl`: project name, region, history retention, org id null when empty / set when given, Keycloak role + database names, connection-string outputs (moved from the Neon runs of `AZ/terraform/tests/deploy.tftest.hcl`)
- [X] T005 [P] [US29] `AZ/modules/container-app/tests/container_app.tftest.hcl`: image reference rendering per input, registry credentials always wired, api probes use `/alive` never `/health`, api startup probe budget, Keycloak housekeeping env, optional Dapr/probes absent when not given (moved runs; module inputs instead of root variables) (R-109-03, R-109-05)
- [X] T006 [P] [US29] `AZ/modules/key-vault/tests/key_vault.tftest.hcl`: vault naming override, no deploy client secret in the vault, secret set with and without SMTP password, grants per app, Dapr component scopes (moved runs)
- [X] T007 [P] [US29] `AZ/modules/platform/tests/platform.tftest.hcl`: resource group, Log Analytics and Container Apps environment names and retention (from `resource_names_follow_the_convention`)
- [X] T008 [US29] `AZ/environments/prod/tests/plan.tftest.hcl` (renamed from `deploy.tftest.hcl`): every variable validation (`expect_failures`), image selection from `release_version` / per-component override end to end, dispatch poll interval wiring, resource names across modules, URLs between apps; plus `tests/equivalence.tftest.hcl` copied from T001 with module addresses
- [X] T009 [US29] Run `count` over T004–T008: total runs/asserts ≥ baseline Azure counts and every baseline run name maps to exactly one new run (list in `S/baseline/azure-mapping.txt`); run the suites → they fail (modules/root missing)

### Implementation

- [X] T010 [US28] **(move)** `git mv AZ/terraform/.terraform.lock.hcl AZ/environments/prod/`, `AZ/terraform/environments/prod.tfvars` → `AZ/environments/prod/prod.tfvars`, `AZ/teardown.ps1` + `AZ/Teardown.psm1` → `AZ/scripts/`, `AZ/tests/*` → `AZ/scripts/tests/`, `AZ/terraform/neon.tf` → `SH/neon/main.tf`
- [X] T011 [US28] `SH/neon/{main,variables,outputs,versions}.tf`: Neon project, Keycloak role + database, connection strings (pooled/direct, JDBC) as outputs; `versions.tf` declares `neon` only (FR-113, FR-114)
- [X] T012 [P] [US28] `AZ/modules/platform/*`: resource group, Log Analytics, Container Apps environment; outputs ids, names, default domain
- [X] T013 [P] [US28] `AZ/modules/container-app/*`: one `azurerm_container_app` with `optional()` inputs and `dynamic` blocks for dapr, ingress, probes, ordered env list, registry secret; `wait_for` input referenced in a `lifecycle.precondition` (R-109-02, R-109-03); outputs name, principal id, fqdn
- [X] T014 [P] [US28] `AZ/modules/key-vault/*`: vault, officer RBAC + 90 s wait, secrets, app grants (app principal ids as input) + 120 s wait, Dapr secret store component; outputs vault name/id, secret ids, Dapr component name
- [X] T015 [US28] `AZ/environments/prod/{main,variables,outputs,providers,versions,backend}.tf`: naming/image/URL locals, `random_password`s, data `azurerm_client_config`, module calls (`platform`, `neon` via `../../../shared/modules/neon`, `key_vault`, `api`/`keycloak`/`web` = `container-app`), same variables with validations and same outputs; `providers.tf` holds the `azurerm` features block and `neon`; `backend.tf` holds `cloud {}` (FR-114, FR-115, R-109-04)
- [X] T016 [US28] Delete the old Azure Terraform code (`AZ/terraform/*.tf`, `AZ/terraform/tests/`, `AZ/terraform/environments/`); `AZ/terraform/README.md` and `terraform.tfvars.example` stay where they are until Phase 3, with their commands updated to the new paths; `.gitignore` per R-109-07
- [X] T017 [US29] Run T004–T008 suites → green; `compare-plans.mjs compare azure AZ/environments/prod` → 0 differences; fix the modules (never the baseline) until both hold
- [X] T018 [US29] Teardown scripts: update paths they resolve (Terraform dir → `environments/<env>`), `AZ/scripts/tests` Pester green
- [X] T019 [US29] `.github/workflows/infra.yml`: discovery job (environment roots + modules with `tests/`) → matrix (fmt, init, validate, test); AWS still on its old root until Phase 2; Pester path `infra/azure/scripts/tests`; `.github/workflows/deploy-azure.yml` → `infra/azure/environments/prod`, same names, inputs, secrets, environment guard; `.github/scripts/*` and error messages (R-109-08)
- [X] T020 [US29] Main session: `.claude/settings.json` Terraform allow rules for `infra/azure/environments/prod` (+ module test rule), `CLAUDE.md` (Commands, Layout), `.claude/agents/infra-engineer.md`, `node .claude/hooks/guard.test.js` fixtures; Markdown still under `infra/` (runbooks, README) updated for the new Azure paths
- [X] T021 [US28] Docs-keeper: `Docs/adrs/0046-infrastructure-layout-environments-modules.md` (environment roots, cloud modules, shared modules, docs location, equivalence check; FR-120)
- [X] T022 Gate: quickstart US29 (Azure) + AWS old-root suite green; `fmt -check -recursive` on `infra/`; Pester both clouds; `check-no-task-ids.sh`; `guard.test.js`; `git grep 'infra/azure/terraform\|infra/azure/tests'` = 0 outside `specs/`; US28 dev-copy check for Azure

## Phase 2 (PR 2): AWS environment root and modules

**Goal**: AWS lives in `AWS/environments/prod` + `AWS/modules/{network,alb,cloudfront,ecs-cluster,ecs-service,secrets}` + `AWS/scripts`, reusing `SH/neon`; plan identical; all AWS assertions kept.
**Independent test**: quickstart US29 for both clouds.

### Tests first

- [X] T023 [P] [US29] `AWS/modules/ecs-service/tests/ecs_service.tftest.hcl`: image references, repository credentials, container definitions per input (env, health check, ports), Dapr init + sidecar present only when given, service discovery / load balancer blocks optional (moved runs)
- [X] T024 [P] [US29] `AWS/modules/network/tests/network.tftest.hcl`: VPC/subnets/SG names, ingress/egress rules (CloudFront prefix list only to ALB, ALB → web/keycloak, web → api) (moved runs)
- [X] T025 [P] [US29] `AWS/modules/alb/tests/alb.tftest.hcl`, `AWS/modules/cloudfront/tests/cloudfront.tftest.hcl`, `AWS/modules/ecs-cluster/tests/ecs_cluster.tftest.hcl`, `AWS/modules/secrets/tests/secrets.tftest.hcl`: listener rules + origin-verify header, distributions + security headers, log groups/namespace, secret set and IAM least privilege (moved runs)
- [X] T026 [US29] `AWS/environments/prod/tests/plan.tftest.hcl` (renamed) with validations and wiring; `tests/equivalence.tftest.hcl` with module addresses
- [X] T027 [US29] Run `count` (≥ baseline AWS, `S/baseline/aws-mapping.txt`); suites fail (modules missing)

### Implementation

- [X] T028 [US28] **(move)** lock file, `prod.tfvars`, teardown + Pester tests to `AWS/environments/prod` and `AWS/scripts/`
- [X] T029 [P] [US28] `AWS/modules/network/*`, `AWS/modules/alb/*`, `AWS/modules/cloudfront/*`, `AWS/modules/ecs-cluster/*`
- [X] T030 [P] [US28] `AWS/modules/secrets/*` (drop the two old `moved {}` blocks, R-109-06) and `AWS/modules/ecs-service/*` (`wait_for` precondition, R-109-02; optional Dapr sidecars, R-109-03)
- [X] T031 [US28] `AWS/environments/prod/*` root (naming, images, `random_password`s incl. origin-verify, module calls incl. `SH/neon`, variables + validations, outputs, providers, backend)
- [X] T032 [US28] Delete the old AWS Terraform code (`AWS/terraform/*.tf`, `tests/`, `environments/`); README + example stay until Phase 3, commands updated
- [X] T033 [US29] Suites green; `compare-plans.mjs compare aws AWS/environments/prod` → 0 differences
- [X] T034 [US29] Teardown paths + Pester; `infra.yml` AWS entries; `deploy-aws.yml`; CI scripts; settings allow rules, CLAUDE.md, agent notes, guard test, Markdown under `infra/` for AWS paths
- [X] T035 Gate: quickstart US28 + US29 both clouds; Pester; `check-no-task-ids.sh`; `guard.test.js`; `git grep 'infra/aws/terraform\|infra/aws/tests'` = 0 outside `specs/`

## Phase 3 (PR 3): Documentation under Docs/, references — closes #109

**Goal**: no Markdown under `infra/`, one deployment document per cloud, no old path anywhere.
**Independent test**: quickstart US30.

- [X] T036 [US30] Test first: `.github/scripts/check-infra-layout.sh` (+ `check-infra-layout.test.sh`): fails when a `.md` file exists under `infra/` or an old path (list of FR-119) appears outside `specs/`; wired in `infra.yml`; verified failing on the current tree (moved to its own unfiltered `layout.yml` after review)
- [X] T037 [P] [US30] Docs-keeper: `Docs/deployment/azure.md` and `Docs/deployment/aws.md` merged from runbook + GitHub Actions setup + Terraform README per cloud (R-109-10), with "Infrastructure state" and "Secrets and variables" sections; delete the sources and both `terraform.tfvars.example`; `.gitignore` drops `!*.tfvars.example`
- [X] T038 [P] [US30] Docs-keeper: **(move)** `infra/ci-setup.md` → `Docs/deployment/ci-setup.md`, `infra/keycloak/admin-runbook.md` → `Docs/deployment/keycloak-admin.md`; translate `infra/keycloak/themes/birrapoint/README.md` + `login/messages/README.md` into `Docs/design/keycloak-theme.md` and delete them; Keycloak image build context verified (infra-engineer)
- [X] T039 [P] [US30] qa-engineer: **(move)** `infra/perf/api-budgets.js` → `tests/perf/api-budgets.js`; header comment and docs commands updated
- [X] T040 [US30] Docs-keeper: notes with new paths in ADR-0016, 0022, 0023, 0026, 0036; README, `CLAUDE.md`, `specs/001-birrapoint-mvp/quickstart.md`, `research.md`, `Docs/arquitectura_viva.md`; links between docs
- [X] T041 [US30] Remaining references: workflows' comments/messages, `.github/scripts/*`, `.claude/*`, teardown scripts → T036 check green
- [X] T042 Gate: quickstart US28–US30; all infra gates; `check-no-task-ids.sh`; `guard.test.js`; PR body `Closes #109`

## Dependencies

- T001–T003 before every move (baseline). T004–T009 before T010–T016. T017 needs T011–T016. T019/T020 need T015.
- Phase 2 starts after PR 1 merges; Phase 3 after PR 2 merges.
- [P] tasks in the same block touch different folders and can run in parallel within one agent brief.

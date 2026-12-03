# Feature Specification: Infrastructure by cloud, environment and module; deployment docs under Docs/

**Feature Branch**: `feature/109-infra-layout`

**Created**: 2026-12-02

**Status**: Approved

**Input**: GitHub issue #109 — "Reorganize infra by cloud, environment and module; move infra docs to Docs/". Each cloud's flat Terraform root (`infra/<cloud>/terraform/*.tf`) becomes environment roots (`infra/<cloud>/environments/<env>/`) that compose reusable modules (`infra/<cloud>/modules/<x>/`, `infra/shared/modules/neon/`), so a new environment is a new folder. All documentation leaves `infra/` for `Docs/`. Only `prod` exists. Pure restructuring: deployed resources, names and behaviour do not change.

**Baseline**: `specs/001-birrapoint-mvp/` (US1–US14, FR-001–FR-065, SC-001–SC-013) and the features after it up to `specs/141-module-projects/` (US24–US27, FR-102–FR-112, SC-029–SC-034). Ids in this spec continue that sequence. They describe structural rules for the infrastructure code and its documentation, not product behaviour: no product requirement is added or changed.

## Clarifications

### Session 2026-12-02

- Q: One PR or several? → A: Three sequential PRs (FR-121): (1) Azure environment root and modules, the shared Neon module, the layout ADR and the spec/plan/tasks; (2) AWS environment root and modules; (3) documentation moved to `Docs/` and the remaining reference clean-up. Each later PR branches from `main` after the previous one merges; all reference #109 and the last one closes it.
- Q: Does any HCP Terraform workspace already hold state? → A: No. The infrastructure was never applied to a real account, so only resource addresses change and no `moved {}` blocks are added (FR-116).

## User Scenarios & Testing *(mandatory)*

The actors are the developers and operators who maintain and deploy BirraPoint's infrastructure, and
the reviewers who read their changes. Organizers, judges and the running application see no change.

### User Story 28 - A new environment is a new folder (Priority: P1)

An operator who needs a second environment (for example `dev`) copies the `prod` environment folder of
a cloud, adjusts its variable values and points it at a new state workspace. The building blocks
(platform, secrets, applications, network, database) are reused as they are; nothing in them is copied
or edited.

**Why this priority**: It is the reason for the issue: today one flat root per cloud means a new
environment would duplicate every resource definition.

**Independent Test**: Copy a cloud's `prod` environment folder to a scratch `dev` folder, change the
environment name and workspace, run its validation and mocked tests, and check they pass with no edit
outside that folder.

**Acceptance Scenarios**:

1. **Given** the reorganized infrastructure, **When** a cloud's tree is listed, **Then** it contains `environments/prod/` (the only place with providers, backend, per-environment values, lock file and wiring tests), `modules/<x>/` (one folder per building block, each with its own tests where it owns rules) and `scripts/` (teardown and its tests).
2. **Given** a copy of `environments/prod/` named `dev` with its environment name and workspace changed, **When** it is validated and its mocked tests run, **Then** both pass and no file under `modules/` or `infra/shared/` changed.
3. **Given** the Neon database definition used by both clouds, **When** either cloud's environment is planned, **Then** both use the same shared module and no copy of it exists per cloud.

---

### User Story 29 - Nothing deployed changes (Priority: P1)

A reviewer can trust the restructuring: for each cloud, planning the new environment root produces the
same resources with the same attributes as planning the old flat root; only the resource addresses
change. Every existing test assertion is kept and passes, now next to the code it checks.

**Why this priority**: A restructuring that changes the infrastructure is a defect; this story is the
safety net for the others.

**Independent Test**: For each cloud, produce the plan of the old root and of the new environment root
with the same inputs and mocked providers, normalize the addresses and compare; run every module and
environment test suite and the teardown tests.

**Acceptance Scenarios**:

1. **Given** the same input values, **When** the old root and the new environment root of a cloud are planned, **Then** the set of resources and each resource's attributes are identical; only addresses differ (`module.<x>.…`).
2. **Given** the old test suite of a cloud, **When** its assertions are compared with the new module and environment suites, **Then** every assertion exists in exactly one new suite and every suite passes.
3. **Given** the teardown scripts at their new location, **When** their tests run, **Then** they pass and the scripts still find the environment they tear down.
4. **Given** the deploy workflows, **When** they run against the new layout, **Then** they target `infra/<cloud>/environments/prod` with the same workflow names, inputs, secrets and environment guard as before.

---

### User Story 30 - All documentation lives under Docs/ (Priority: P2)

A developer or operator looking for how to deploy, set up CI, administer Keycloak or understand the
login theme finds it under `Docs/`, one document per cloud instead of three overlapping ones, all in
English. `infra/` holds only code, configuration and tests.

**Why this priority**: It removes duplicated and scattered documentation, but the layout of US28 and
the safety of US29 are useful without it.

**Independent Test**: List Markdown files under `infra/` (expect none); open `Docs/deployment/azure.md`
and `Docs/deployment/aws.md` and follow their "Infrastructure state" section; search the repository for
every old path and find none.

**Acceptance Scenarios**:

1. **Given** the reorganized repository, **When** Markdown files under `infra/` are listed, **Then** there are none.
2. **Given** a cloud's former runbook, CI setup guide and Terraform README, **When** `Docs/deployment/<cloud>.md` is read, **Then** it covers all of their content once, plus an "Infrastructure state" section (workspace creation, Local execution mode, personal login versus team token, the environment guard, generated secrets held in plain text in the state).
3. **Given** a developer who needs to pass the three deploy secrets, **When** they read the deployment docs, **Then** the docs explain a git-ignored variables file or environment variables, and no example variables file remains in the repository.
4. **Given** any old path (`infra/<cloud>/terraform`, `infra/<cloud>/tests`, the old runbooks, `infra/perf`, `infra/ci-setup.md`), **When** the repository is searched, **Then** it is not found anywhere (instructions, ADR notes, scripts, workflows, agent and permission settings, hook tests).

### Edge Cases

- A rule that spans modules (for example an application's environment value that comes from the secrets module): its assertion stays in the environment's wiring tests, not in a module (FR-117).
- A value generated per environment (random passwords, Keycloak admin credentials): it stays in the environment root and is passed to the modules, so two environments never share it (FR-114).
- A variable validation declared on the old root: it stays on the environment root's variable with the same rule and message (FR-116).
- The Keycloak image build copied the theme READMEs: deleting them must not break the image build (FR-118).
- Local leftovers that are not tracked (an old `.terraform/` directory, an untracked `environments/prod/prod.tfvars` or empty `environments/dev/` in a working copy): they are not part of the change and are not committed (FR-115).
- A workflow or permission rule that names the old path: it fails or prompts after the move, so every one is updated in the same PR that moves the path (FR-119, FR-121).

## Requirements *(mandatory)*

### Functional Requirements

- **FR-113**: Infrastructure code MUST be organized per cloud as `infra/<cloud>/environments/<env>/`, `infra/<cloud>/modules/<module>/` and `infra/<cloud>/scripts/`, with the Neon definition used by both clouds in `infra/shared/modules/neon/` and `infra/keycloak/` left where it is. Azure modules MUST be `platform` (resource group, Log Analytics, Container Apps environment), `key-vault` (vault, access and propagation waits, application secrets, Dapr secret store component) and `container-app` (one generic application, used for api, keycloak and web). AWS modules MUST be `network`, `alb`, `cloudfront`, `ecs-cluster`, `ecs-service` (one generic task and service, used for api, keycloak and web) and `secrets` (secrets and the execution and task roles). Only `prod` exists.
- **FR-114**: Each module MUST contain `main.tf`, `variables.tf`, `outputs.tf` and a `versions.tf` that declares required providers only. Provider configuration and the backend MUST live only in the environment root. Values generated or chosen per environment (random passwords and similar) MUST live in the environment root and be passed to the modules.
- **FR-115**: Each environment root MUST hold `main.tf`, `variables.tf`, `outputs.tf`, `providers.tf`, `versions.tf`, `backend.tf`, `<env>.tfvars`, its dependency lock file and a `tests/` folder. The backend MUST keep HCP Terraform with Local execution mode, configured by organization and workspace environment variables, with one workspace per cloud and environment. `prod.tfvars` replaces `environments/prod.tfvars`. Untracked local files are not part of the change.
- **FR-116**: For each cloud, planning the new environment root MUST produce the same resources with the same attributes as the old flat root given the same inputs; only addresses change. Resource names MUST stay `birrapoint-<environment>-<acronym>` (ADR-0021), and every variable validation, probe rule and Dapr setting MUST stay as it is. No resource is added or removed, no provider version changes, and no `moved {}` blocks are added because no workspace holds state.
- **FR-117**: Each cloud's single test file MUST be split: rules owned by a module (image references, probes, naming) MUST move to `modules/<module>/tests/` and run against that module; wiring and variable validations MUST stay in `environments/prod/tests/plan.tftest.hcl`. Every current assertion MUST be kept, exactly once, and every module and environment suite MUST pass. The teardown tests MUST pass from `infra/<cloud>/scripts/tests/`. The performance budget script MUST move to `tests/perf/`.
- **FR-118**: Documentation MUST leave `infra/`: each cloud's runbook, CI setup guide and Terraform README MUST be merged, without repetition, into `Docs/deployment/<cloud>.md` with an "Infrastructure state" section (workspace creation, Local execution mode, personal login versus team token, the environment guard, generated secrets held in plain text in the state). The shared CI setup MUST move to `Docs/deployment/ci-setup.md`, the Keycloak admin runbook to `Docs/deployment/keycloak-admin.md`, and the Spanish theme READMEs MUST be translated into `Docs/design/keycloak-theme.md` and deleted without breaking the image build. The example variables files MUST be deleted and the docs MUST explain how to pass `smtp_password`, `dockerhub_username` and `dockerhub_token` through a git-ignored variables file or environment variables. `infra/` MUST contain no Markdown file. All docs in English.
- **FR-119**: The workflows MUST keep their names (`infra.yml`, `deploy-azure.yml`, `deploy-aws.yml`), inputs and secrets, and target `infra/<cloud>/environments/prod`; `infra.yml` MUST also run the module test suites (one job per cloud and module). Every reference to an old path MUST be updated — project instructions (commands, layout), README, `quickstart.md`, `research.md`, the living architecture document, CI scripts and their error messages, the permission rules for Terraform commands, the infrastructure agent's notes, the guard hook tests and the teardown scripts — and a repository search MUST find no old path outside `specs/` and the ADRs up to ADR-0046 (history: those ADRs carry a note with the new path per FR-120, not a rewrite; later ADRs and the template are checked), enforced in CI on every PR.
- **FR-120**: The layout decision (environment roots, cloud modules, shared modules, documentation location) MUST be recorded as an architecture decision. ADR-0016, ADR-0022, ADR-0023, ADR-0026 and ADR-0036 MUST get a short note with the new paths, not a rewrite.
- **FR-121**: Delivery MUST be three sequential pull requests: (1) Azure environment root and modules, shared Neon module, layout ADR, spec, plan and tasks; (2) AWS environment root and modules; (3) documentation moved to `Docs/` and the remaining reference clean-up. Each MUST leave the main line building and every infrastructure gate green, update in the same PR every reference to a path it moves, and put pure file moves in their own commit before commits that change content. All reference #109; the last one closes it.

### Key Entities

- **Environment root**: one per cloud and environment; the only place with providers, backend, per-environment values, lock file and wiring tests; composes the modules.
- **Module**: one reusable building block of one cloud (or shared by both), with its own inputs, outputs, required providers and, when it owns rules, its own tests.
- **State workspace**: one remote state per cloud and environment.
- **Deployment document**: one per cloud under `Docs/deployment/`, plus the shared CI setup and the Keycloak admin guide.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-035**: For each cloud, 0 differences in the set of resources and their attributes between the old root's plan and the new environment root's plan (same inputs, mocked providers, addresses normalized).
- **SC-036**: 100% of today's test assertions kept (Azure: 23 test runs, AWS: 45 test runs, counted before and after), each in exactly one suite; 100% of module, environment and teardown suites pass.
- **SC-037**: 0 Markdown files under `infra/` and 0 repository hits for any old path outside `specs/` and ADR-0001..0046 after the last PR.
- **SC-038**: Adding a `dev` environment needs 0 edits under `modules/` or `infra/shared/`: one copied folder, its variable values and one new workspace.
- **SC-039**: Each cloud's deployment knowledge lives in 1 document instead of 3.

## Assumptions

- Pure restructuring: no product requirement, application code, container image content (other than the removed theme READMEs) or deployed resource changes; the FR/SC ids above are structural rules so tests and docs can cite them.
- No new tool, provider or provider version: no constitution amendment is needed (the stack of Terraform with HCP state, Azure Container Apps, AWS ECS and Neon is unchanged).
- The infrastructure was never applied to a real account; the HCP workspaces are empty, so no state migration is needed. Operators create the workspace names the docs give when they first deploy.
- No `dev` environment is created; the layout only has to make it a copy.
- The Dapr/RabbitMQ infrastructure planned in #152 lands in this layout afterwards.
- The real `terraform apply` stays a human action, per the runbooks; no agent applies to a cloud account.

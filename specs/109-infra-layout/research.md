# Research: Infrastructure by cloud, environment and module

Decisions taken while planning #109. Format: Decision / Rationale / Alternatives.

## R-109-01 — How to prove "no change in the plan" without a cloud account

- **Decision**: a dedicated `tests/equivalence.tftest.hcl` per root with the same `mock_provider` blocks and fixed
  variables as today's suite, one `run` with `command = plan`, executed with `terraform test -verbose` (prints the
  plan). With mocked providers, computed attributes stay `(known after apply)` at plan time, so the output is
  deterministic. `specs/109-infra-layout/scripts/compare-plans.mjs` (Node, no packages) extracts each resource block,
  removes `module.<name>.` prefixes and module instance keys, sorts blocks and attributes, and diffs the old baseline
  (captured before the first move, stored in `specs/109-infra-layout/baseline/`) with the new root. Expected: empty diff.
- **Rationale**: `terraform plan` against a real or empty workspace needs cloud credentials, and agents never touch a
  cloud account. Mock providers already run in CI; `-verbose` exposes every planned attribute.
- **Alternatives**: plan against an empty HCP workspace (needs Azure/AWS credentials — human only, optional extra
  check in the runbook); `terraform show -json` (not available from `terraform test`); asserting every attribute in
  HCL (thousands of asserts, brittle).

## R-109-02 — Cross-module ordering without cycles

- **Decision**: no whole-module `depends_on` between modules that reference each other. A module that must wait for
  resources of another receives them as an input (`wait_for = list(string)` of ids/arns) and references it in a
  `lifecycle { precondition { condition = var.wait_for != null ... } }` on the dependent resource. The precondition
  creates the graph edge to exactly those resources and changes no planned attribute.
  - Azure: `container-app` (api, keycloak) waits for `module.key_vault` secret ids; `key-vault` receives the app
    principal ids (`module.api.principal_id`, …) for its grants. Edges are resource-level, so no cycle.
  - AWS: `ecs-service` waits for secret version ids and IAM policy ids from `secrets`, and listener-rule arns from `alb`.
- **Rationale**: keeps today's ordering (first revision finds its secrets; services start after their target-group rule)
  while the module list stays the one fixed by the issue.
- **Alternatives**: module-level `depends_on` (cycle: vault grants need app identities); moving app grants into the
  container-app module (splits the `key-vault` responsibilities the issue groups and the single propagation wait);
  `terraform_data` relay resources (adds resources → plan differs).

## R-109-03 — Shape of the generic app modules

- **Decision**: `container-app` (Azure) and `ecs-service` (AWS) take one object per concern with `optional()`
  attributes defaulting to `null`, rendered with `dynamic` blocks: `dapr` (app id), `ingress` (external flag, port),
  `probes` (startup/readiness/liveness, each optional, each field optional), `env` (ordered `list(object({name, value}))`
  for Azure; `map(string)` for AWS, converted exactly as today), sizes, replicas. AWS `ecs-service` also takes an
  optional `dapr` sidecar object (component YAML, images, ports), optional `service_discovery` registry arn (the Cloud Map service itself lives in `ecs-cluster`: a `count`/`for_each` in `ecs-service` would change its address beyond the module prefix) and optional
  `load_balancer` (target group arn, container port). Values that differ per app (names, images, env values) are
  computed in the environment root, where the naming locals live.
- **Rationale**: one definition per app kind (FR-113) with byte-identical output; absent blocks stay absent.
- **Alternatives**: three dedicated modules per cloud (duplicated registry/identity/ingress code); passing raw
  container definitions JSON from the root (moves the rules the issue wants tested on the module back to the root).

## R-109-04 — Where values and validations live

- **Decision**: environment root keeps every input variable with its current validation and description, the naming
  locals (`birrapoint-<env>-<acronym>`, ADR-0021), image resolution, URLs, `random_password` resources and outputs.
  Modules take plain typed variables (no duplicated validation) and expose only what callers need (ids, names,
  principal ids, URLs, connection strings for Neon).
- **Rationale**: FR-114 (per-environment values in the root); validations tested once (FR-117).
- **Alternatives**: validations in modules (duplicated, and the issue keeps them in the environment's tests).

## R-109-05 — Splitting today's test files

- **Decision**: each `run` of `deploy.tftest.hcl` goes, unchanged in intent, to exactly one place:
  - module suite when every resource it asserts on is inside one module and its inputs can be given directly
    (image references and probes → `container-app` / `ecs-service`; naming of resources owned by a module → that
    module; Neon role/database names → `shared/modules/neon`);
  - `environments/prod/tests/plan.tftest.hcl` for wiring across modules (env values that come from another module,
    Dapr scopes, secret names granted to each app, URLs) and every variable validation (`expect_failures`).
  The file is renamed `plan.tftest.hcl`. A count of `run` and `assert` blocks before and after is recorded in
  `baseline/` (SC-036). Assertions are rewritten only in their addresses (`module.x.…`) and inputs.
- **Rationale**: FR-117; module rules are checked where the code lives, wiring where modules meet.
- **Alternatives**: keep one big suite in the environment (does not meet FR-117).

## R-109-06 — Existing `moved {}` blocks and old addresses

- **Decision**: drop the two `moved {}` blocks in AWS `secrets.tf` (`aws_secretsmanager_secret.dockerhub[0]` → single);
  add none (spec clarification: no workspace holds state).
- **Rationale**: they only matter for an existing state; there is none.

## R-109-07 — Lock files, `.gitignore`, tfvars

- **Decision**: `git mv` each old root's `.terraform.lock.hcl` to its environment root (no `init -upgrade`, same
  versions). `.gitignore`: replace `!infra/<cloud>/terraform/environments/*.tfvars` with
  `!infra/*/environments/*/*.tfvars`, then re-ignore `infra/*/environments/*/terraform.tfvars` and
  `infra/*/environments/*/*.auto.tfvars` (the negation would otherwise un-ignore the secrets file; guarded by
  `.github/scripts/gitignore-secrets.test.sh`); add `infra/**/modules/**/.terraform.lock.hcl` and
  `infra/shared/**/.terraform.lock.hcl`; drop `!*.tfvars.example` in PR 3 when the examples go.
- **Rationale**: FR-115; provider versions unchanged.

## R-109-08 — CI layout for module tests

- **Decision**: `infra.yml` keeps its name and triggers; a small discovery job lists `infra/*/environments/*` and every
  `infra/**/modules/*` that has a `tests/` folder, and feeds a matrix job that runs `fmt -check`, `init -backend=false`,
  `validate`, `test` per entry (one job per cloud and module, FR-119). Teardown Pester jobs point to
  `infra/<cloud>/scripts/tests`. Error messages and CI scripts name the new paths.
- **Rationale**: new modules and environments are picked up without editing the workflow (SC-038).
- **Alternatives**: static matrix (forgets new modules).

## R-109-09 — HCP workspaces

- **Decision**: one workspace per cloud and environment, named `birrapoint-<cloud>-<env>` (today's AWS docs already use
  `birrapoint-aws-prod`); still selected through `TF_CLOUD_ORGANIZATION` / `TF_WORKSPACE`; the deploy workflows'
  environment guard is unchanged. Documented in the "Infrastructure state" section of each deployment doc (PR 3).

## R-109-10 — Docs merge

- **Decision**: `Docs/deployment/<cloud>.md` = Overview → Prerequisites → Infrastructure state → Secrets and variables
  (git-ignored `terraform.tfvars` or `TF_VAR_*`) → GitHub Actions setup → Deploy → Operate/teardown → Neon compute
  budget → Troubleshooting; duplicated paragraphs kept once. The theme READMEs become `Docs/design/keycloak-theme.md`
  (English). The Keycloak Dockerfile copies the theme folder, not the READMEs by name; verify the image build context
  still works (FR-118 edge case).

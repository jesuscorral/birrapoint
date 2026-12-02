# 0046 - Infrastructure layout: environment roots and shared modules

**Status:** Accepted
**Date:** 2026-12-02

## Context
Each cloud (`infra/azure`, `infra/aws`) has one flat Terraform root with the providers, backend, resources and values mixed together. Runbooks, setup guides and design notes sit next to the code in `infra/`. Tests do not separate resource logic from wiring. Adding a second environment (for example staging) would mean copying the whole root and letting the copies drift. Issue #109 (FR-113 to FR-121) asks for a layout where a new environment is cheap and the infrastructure code has one place per concern. The cloud stays a per-deployment choice (ADR-0023). Neither root has been applied to a real workspace yet.

## Decision
- **Environment roots:** `infra/<cloud>/environments/<env>` holds the providers, the HCP Terraform backend and the per-environment values. Nothing else may declare them.
- **Modules:** cloud resources live in `infra/<cloud>/modules/*`. The Neon Postgres module is shared at `infra/shared/modules/neon`, because both clouds use it.
- **Workspaces:** one HCP Terraform workspace per cloud and environment, named `birrapoint-<cloud>-<env>`. Terraform workspaces inside one root are not used.
- **App modules:** they are generic, with optional blocks (Dapr, secrets, ingress) switched by inputs. There is no one-module-per-app layout.
- **Ordering:** modules that reference each other (Azure apps wait for Key Vault secrets while the vault grants need the apps' identities; AWS services wait for secret versions, IAM policies and listener rules) never use a whole-module `depends_on`, which would create a cycle. The waiting resource takes the upstream ids in a `wait_for` input referenced only in a `lifecycle.precondition`: the graph edge goes to exactly those resources and no planned attribute changes.
- **Tests:** rules owned by a module (image references, probes, naming) are tested on the module; wiring and variable validations stay in the environment root's `plan.tftest.hcl`. Every assertion of the old suites is kept exactly once. A plan-equivalence check (`terraform test -verbose` with mocked providers, module prefixes stripped) shows the new roots plan the same resources and attributes as the old flat roots.
- **CI:** a discovery job finds every `environments/*` root and every module with a `tests/` folder, and a matrix runs format, validate and tests for each. A new environment or module needs no workflow edit.
- **Docs:** all infrastructure documentation moves out of `infra/`: one document per cloud plus the CI setup and the Keycloak admin guide in `Docs/deployment`, the login theme notes in `Docs/design`. `infra/` holds no Markdown.
- **Delivery:** three sequential PRs: Azure (with the shared Neon module), AWS, then docs and remaining references.

## Consequences
- A new environment is a copy of an environment folder, new values and a new HCP workspace. No resource code is duplicated.
- Modules now have interfaces (variables, outputs) that must be maintained and versioned with their callers. This is more ceremony than a flat root.
- Generic app modules with optional blocks have more inputs and more conditional logic than purpose-built ones. Tests must cover the on and off combinations.
- No `moved` blocks are written, because no workspace has applied the old flat root, so resource addresses can change freely. If a workspace is applied before this lands, or in a later refactor, state moves will need `moved` blocks.
- Plan-equivalence with mocked providers proves the resource set, not provider-side behaviour. A real plan against a workspace remains a human step.
- Permission rules per path do not follow a copied environment: `.claude/hooks/guard.js` blocks `terraform state|import|force-unlock|taint` for any `-chdir`, and the ordering edge created by `wait_for` is checked in CI (`.github/scripts/check-secret-ordering.sh`) because its precondition looks removable.
- Moving docs breaks old links. Cross-references must be updated in the same change.

## Alternatives rejected
- **Terragrunt:** adds a tool, a second config language and a CI dependency to solve what plain roots and modules already solve at this size.
- **Terraform workspaces per environment in one root:** one root and one backend for all environments blurs the blast radius, hides per-environment values in conditionals, and does not fit HCP workspaces with separate variables and access.
- **One module per app:** repeats near-identical code for each app. Generic modules with optional blocks keep one implementation.

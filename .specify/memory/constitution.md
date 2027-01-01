<!--
Sync Impact Report
==================
Version change: 1.9.0 → 1.10.0 (MINOR — the stack gains a message broker: RabbitMQ, CloudAMQP in the cloud)
Modified principles: none
Modified sections: Technology & Architecture Constraints (new Message broker line, MassTransit 8.5.x, Deployment).
Templates: none affected. CLAUDE.md version reference ✅ updated.
Migration impact: none; the PostgreSQL transport stays supported and is the default without the setting (ADR-0059).
Follow-up TODOs: the cloud deployments change in a second step.

Previous report (v1.9.0):
Version change: 1.8.0 → 1.9.0 (MINOR — third anonymous exception: endpoints that production never maps)
Modified principles: VII (Security by Default) — development and test aids may be anonymous if they are never mapped in
  production (the simulated payment page, the OpenAPI document).
Modified sections: none
Templates: none affected. CLAUDE.md version reference ✅ updated.
Migration impact: none; the code already complies (ADR-0052, ADR-0053).
Follow-up TODOs: none

Previous report (v1.8.0):
Version change: 1.7.1 → 1.8.0 (MINOR — self-service registration: BREWER role, anonymous public listing, Stripe)
Modified principles: VII (Security by Default) — third role `BREWER`; roles granted only in Keycloak after an explicit
  user action; the two approved anonymous exceptions are named; payment data never reaches BirraPoint.
Modified sections: Technology & Architecture Constraints (Identity: roles; new Payments line: Stripe Connect and `Stripe.net`).
Templates: none affected. CLAUDE.md version reference ✅ updated.
Migration impact: none in this change. The code follows in the children of #178 (ADR-0049 to ADR-0052).
Follow-up TODOs: none.

Previous report (v1.7.1):
Version change: 1.7.0 → 1.7.1 (PATCH — MassTransit also carries in-module background work; no new dependency)
Modified principles: none
Modified sections: Technology & Architecture Constraints (Backend: the MassTransit line covers integration events
  between modules and background work inside a module, which replaces the custom DB job queue; ADR-0047).
Templates: none affected. CLAUDE.md version reference ✅ updated.
Follow-up TODOs: none (resolved: `BuildingBlocks.Jobs` removed and CLAUDE.md background conventions updated with #151 PR 3).

Previous report (v1.7.0):
Version change: 1.6.1 → 1.7.0 (MINOR — backend stack gains MassTransit for integration events between modules)
Modified principles: none
Modified sections: Technology & Architecture Constraints (Backend: MassTransit 8.x pinned to 8.5.12 (Apache 2.0, same
  licensing policy as MediatR 12.x) with the PostgreSQL SQL transport (`MassTransit.SqlTransport.PostgreSql`) and the
  EF Core transactional outbox/inbox in one shared `messaging` context joined to each module's transaction; Dapr stays for secrets only, Dapr pub/sub is not adopted;
  ADR-0045, supersedes ADR-0042).
Templates: none affected. CLAUDE.md version reference and Stack line ✅ updated.
Follow-up TODOs: none (`BuildingBlocks.Messaging` removed, `CLAUDE.md` and `Docs/arquitectura_viva.md` updated).

Previous report (v1.6.1):
Version change: 1.6.0 → 1.6.1 (PATCH — Terraform root paths follow the environment/module layout of
  ADR-0046; no rule change)
Modified sections: Technology & Architecture Constraints (Deployment: root paths).
Templates: none affected. CLAUDE.md version reference ✅ updated.
Follow-up TODOs: none

Previous report (v1.6.0):
Version change: 1.5.1 → 1.6.0 (MINOR — post-MVP workflow: features start from a GitHub issue)
Modified principles: I (Spec-Driven Development) — each feature originates in a GitHub issue and
  gets its own `specs/NNN-<slug>/` folder; `specs/001-birrapoint-mvp/` is the baseline product spec
  and living contracts. III — wording (`tasks.md` is per feature).
Modified sections: Technology & Architecture Constraints (stack now defined here; the retired
  `Docs/01-Definicion-Tecnologica.md` is no longer referenced), Development Workflow & Quality Gates.
Templates: spec/plan/tasks templates ✅ compatible; CLAUDE.md, `/deliver`, docs-keeper,
  senior-code-reviewer, session-start hook, PR + issue templates ✅ updated (ADR-0040).
Follow-up TODOs: none

Previous report (v1.5.1):
Version change: 1.5.0 → 1.5.1 (PATCH — wording aligned with the T145 implementation; no rule change)
Modified sections:
  - Technology & Architecture Constraints / Deployment / AWS: the API is reached through a private
    service-discovery DNS name (Cloud Map) instead of ECS Service Connect — the web's nginx
    resolves its upstream per request through `resolver`, which ignores the /etc/hosts entries
    Service Connect relies on (ADR-0023 update, R-21, PR #62 review M2).
Templates: ADR-0023 and research R-21 already record the change ✅
Follow-up TODOs: none

Previous report (v1.5.0, 2026-10-04):
Version change: 1.4.0 → 1.5.0 (MINOR — alternative cloud deployment target added; no principle removed)
Modified principles: none
Modified sections:
  - Technology & Architecture Constraints / Deployment (user decision 2026-10-04, ADR-0023):
    * BirraPoint deploys to EITHER Azure Container Apps (+ Key Vault) OR AWS ECS Fargate
      (+ ALB + CloudFront + Secrets Manager); a single run never deploys both;
    * each target is its own Terraform root with its own remote state (HCP Terraform workspace),
      teardown and pipeline; only the Docker Hub images, `infra/keycloak` and the Neon account
      are shared;
    * secrets on both targets are read at runtime through a Dapr secret store component, so the
      images stay cloud-agnostic; naming `birrapoint-<environment>-<acronym>` applies to both.
Added sections: none
Removed sections: none
Templates:
  - CLAUDE.md ✅ updated (commands, layout, infra stack)
  - specs/001-birrapoint-mvp/spec.md (clarification), plan.md, research.md (R-21), tasks.md
    (T144–T146), quickstart.md ✅ updated
Follow-up TODOs: AWS stack itself is pending (T145, T146)

Previous report (v1.4.0, 2026-09-27):
Version change: 1.3.1 → 1.4.0 (MINOR — cloud secret management and resource naming added)
Modified principles: none (Principle VII already allows "environment variables or secret stores")
Modified sections:
  - Technology & Architecture Constraints / Deployment (user decision 2026-09-27, ADR-0021):
    * every deployed resource is named birrapoint-<environment>-<resource acronym> (environment
      default PROD);
    * production secrets live in Azure Key Vault; every Container App runs with a system-assigned
      managed identity holding read-only access to it; apps read secrets at runtime through a
      Dapr secret store component (Dapr sidecar on Azure Container Apps), never as Container Apps
      secrets/settings — the Docker Hub pull token is the one registry-level exception.
    * Dapr (`Dapr.Extensions.Configuration` for the API) joins the approved stack for this purpose
      only; local development is unaffected (no sidecar, plain settings from the AppHost).
Added sections: none
Removed sections: none
Templates:
  - .specify/templates/*.md ✅ compatible (no deployment-tool references)
  - CLAUDE.md ✅ updated (approved stack, commands, repository layout)
  - specs/001-birrapoint-mvp/plan.md (Principle VII row), quickstart.md, tasks.md (T142) ✅ updated
  - Docs/01-Definicion-Tecnologica.md ⚠ pending (legacy Spanish product definition; superseded
    by the English spec)
Follow-up TODOs: none

Previous report (v1.3.1, 2026-09-24):
Version change: 1.3.0 → 1.3.1 (PATCH — container registry swapped; no principle or topology change)
Modified principles: none
Modified sections:
  - Technology & Architecture Constraints / Deployment: container images are published to Docker
    Hub (user decision 2026-09-24) instead of Azure Container Registry; Terraform no longer
    provisions a registry. Private repositories are pulled with a Docker Hub access token injected
    as a Container Apps registry secret. Everything else in the v1.3.0 amendment below stands.
Added sections: none
Removed sections: none
Templates:
  - Docs/01-Definicion-Tecnologica.md ✅ updated (§5 registry)
  - CLAUDE.md ✅ updated (repository layout)
  - specs/001-birrapoint-mvp/plan.md, research.md (R-17), tasks.md (T096), quickstart.md ✅ updated
Follow-up TODOs: none

Previous report (v1.3.0, 2026-09-23):
Version change: 1.2.0 → 1.3.0 (MINOR — cloud deployment tooling and database hosting amended)
Modified principles: none
Modified sections:
  - Technology & Architecture Constraints:
    * Deployment: Bicep + Azure Developer CLI (`azd up`) → Terraform (HCL). Terraform provisions
      Azure Container Registry and two Azure Container Apps (frontend, backend) plus Keycloak as
      a third in-environment container app; image build/push remains a prerequisite step
      (CI or `docker build`/`az acr login` + `docker push`) ahead of `terraform apply`, since
      Terraform does not build images the way `azd up` did.
    * Persistence (production): PostgreSQL as an in-environment ACA container → Neon (managed
      Postgres-as-a-service), reached over its pooled connection string injected as an Azure
      Container Apps secret. Self-managed backup/export + restore procedure requirement dropped
      for production (Neon's own point-in-time recovery covers it); local development is
      unaffected — .NET Aspire still orchestrates a local containerized PostgreSQL.
Added sections: none
Removed sections: none
Templates:
  - .specify/templates/plan-template.md ✅ compatible (no deployment-tool references)
  - .specify/templates/spec-template.md ✅ compatible
  - .specify/templates/tasks-template.md ✅ compatible
  - Docs/01-Definicion-Tecnologica.md ✅ updated (§5 Infraestructura rewritten to match)
  - CLAUDE.md ✅ updated (azd/Bicep commands and repository layout references)
  - specs/001-birrapoint-mvp/plan.md ✅ updated (Technical Context, Constitution Check re-check,
    Project Structure tree)
  - specs/001-birrapoint-mvp/research.md ✅ updated (R-16 note, R-17/R-18 superseded + rewritten,
    R-19 database-on-Neon update, dependency justification summary)
  - specs/001-birrapoint-mvp/tasks.md ✅ updated (Phase 16 header + T096/T097/T099)
  - specs/001-birrapoint-mvp/quickstart.md ✅ updated (prerequisites, cloud deployment commands,
    quality gates)
  - Docs/adrs/0010-*.md ✅ updated (stale `infra/bicep/` reference annotated; decision unaffected)
Follow-up TODOs: none
Previous report (v1.2.0, 2026-07-07): local orchestration Docker Compose → .NET Aspire; added
Containerization constraint; added original Deployment constraint (Bicep + azd + in-environment
PostgreSQL).
Previous report (v1.1.0, 2026-07-06): backend stack .NET 8/9 → .NET 10 (LTS).
Previous report (v1.0.0, 2026-07-06): initial ratification of Core Principles I–X,
Technology & Architecture Constraints, Development Workflow & Quality Gates, Governance;
tasks-template test tasks made mandatory per Principle III.
-->

# BirraPoint Constitution

## Core Principles

### I. Spec-Driven Development (NON-NEGOTIABLE)

No implementation without an approved specification, plan, and task list. Every feature starts as
a GitHub issue and MUST progress through the Spec Kit pipeline in its own `specs/NNN-<slug>/`
folder (`NNN` = issue number) — `spec.md` → `plan.md` → `tasks.md` — and each artifact
MUST be reviewed and approved before the next stage begins. Code changes that introduce new
functionality without a corresponding approved task are rejected. Requirements changes discovered
mid-implementation MUST flow back into the spec first; the spec is never silently overridden by
code.

`specs/001-birrapoint-mvp/` is the baseline product specification; its `contracts/` and
`data-model.md` are the living API and data contracts every later feature amends in place.

**Rationale**: The specs under `specs/**` are the single source of truth. Deciding behavior in
code review or ad hoc during implementation destroys traceability and makes AI-assisted
development unsafe.

### II. Modular Monolith with Vertical Slices

The backend is a single deployable ASP.NET Core application organized as a modular monolith. Each
feature is a vertical slice (request + handler + validation + persistence mapping) owning its own
DTOs and logic end to end. Slices MUST NOT reach into another slice's internals; cross-slice
interaction happens only through MediatR messages or explicitly shared contracts. Shared code
lives in a deliberately small shared kernel (cross-cutting infrastructure, domain primitives) —
anything else stays inside its slice. The Angular frontend mirrors this with Feature-Sliced
Design: code is grouped by business feature, not by file type.

**Rationale**: Slice isolation keeps the monolith maintainable and independently testable, and
preserves the option to extract modules later without a rewrite.

### III. Test-First Development (NON-NEGOTIABLE)

TDD is mandatory: tests are written first, verified to fail, then implementation makes them pass
(red → green → refactor). Every slice MUST have handler-level unit tests covering validation and
business rules; every API endpoint MUST have a contract/integration test. Test tasks in a feature's
`tasks.md` are never optional and always precede their implementation tasks. Work is not complete until unit
tests, applicable integration tests, lint/type checks, and the build all pass.

**Rationale**: Tests written after the fact validate what was built, not what was specified.
Test-first keeps the acceptance criteria from the spec executable.

### IV. Simplicity and Design Discipline (KISS, DRY, SOLID)

Prefer the simplest design that satisfies the approved spec (KISS, YAGNI); speculative
abstractions and configuration for imagined futures are rejected. Knowledge MUST NOT be duplicated
(DRY): validation rules, scoring limits, and domain constants live in exactly one place per layer.
SOLID applies pragmatically — small units with a single reason to change, dependencies on
abstractions at slice boundaries — never as ceremony. Any complexity that violates these rules
MUST be justified in the plan's Complexity Tracking table.

**Rationale**: A small team with AI agents ships faster and safer when every piece of code has one
obvious home and no clever indirection.

### V. Minimal, Justified Dependencies

Every new third-party dependency MUST be justified in the plan: what it provides, why the
framework or standard library cannot do it, and its maintenance/health status. Prefer capabilities
already in the approved stack (Angular, .NET, EF Core, SignalR, Keycloak, PostgreSQL, Tailwind,
Dexie.js, MediatR, FluentValidation) before adding anything. Micro-dependencies that save only a
few lines are rejected.

**Rationale**: Each dependency is a permanent security, upgrade, and cognitive cost; the offline
PWA also pays for every kilobyte shipped.

### VI. Clear API Contracts

APIs are contract-first: REST endpoints and SignalR hub events MUST be defined in
`specs/[feature]/contracts/` before implementation and exposed via OpenAPI. Contracts specify
request/response shapes, validation rules, auth requirements, and error responses. Errors MUST use
RFC 7807 Problem Details consistently. Breaking an existing contract requires an explicit spec
amendment and versioning decision — never a silent change the frontend discovers at runtime.

**Rationale**: Frontend, backend, and offline sync are developed against the same contract;
ambiguity there multiplies into every layer, including queued offline payloads.

### VII. Security by Default

Authentication and identity are delegated exclusively to Keycloak (OIDC, Authorization Code +
PKCE) — no custom login, password storage, or token issuance. Every API endpoint requires
authentication and role authorization (`ORGANIZER`, `JUDGE`, `BREWER`) by default; anonymous access
is an explicit, justified exception. The approved exceptions, besides the operational health
endpoints, are:

- the public listing and detail of **published** competitions: read-only, rate limited per client,
  and without any judge, entrant or entry data;
- the payment provider's webhook, which MUST verify the provider's signature before any effect;
- development and test aids that production never maps. They MUST expose no personal data and change
  no state themselves.

Roles exist only in Keycloak and are granted through its Admin API as the result of an explicit user
action (the sign-up path, ADR-0049); the API never issues or alters tokens. A brewer never reaches an
organizer or judge endpoint, and sees only their own entries. Card data never touches BirraPoint: it
is entered on the payment provider's hosted page and is never received, stored or logged.

All input is validated at the API boundary (FluentValidation)
before touching business logic or the database; data access goes through EF Core with
parameterized queries only. Secrets never enter the repository — configuration comes from
environment variables or secret stores. Sensitive data is never logged. Blind-tasting anonymity is
a security invariant: no payload sent to a judge may ever contain brewer or entrant identity.

**Rationale**: The platform handles personal data and competition integrity; a single leaked
brewer identity compromises an entire competition.

### VIII. Accessibility by Default

The PWA MUST meet WCAG 2.1 AA. Every interactive flow MUST be keyboard-navigable and
screen-reader compatible; forms — especially the judge evaluation sheet — MUST have programmatic
labels, visible focus, and error messages announced to assistive technology. Color contrast MUST
satisfy AA ratios, keeping in mind judges work on mobile devices in variable venue lighting.
Drag-and-drop interactions (table ordering) MUST have an accessible alternative. Accessibility
acceptance criteria are part of each feature spec, and accessibility checks are part of each
story's definition of done.

**Rationale**: Judges are conscripted users on their own devices; the product fails if any judge
cannot complete an evaluation.

### IX. Performance Budgets

Every feature plan MUST declare its performance budget in the spec's Success Criteria. Project
defaults, applying unless a plan justifies otherwise: API reads p95 < 200 ms and writes p95
< 500 ms under expected competition load; initial PWA load interactive in < 3 s on a mid-range
mobile device over 4G; initial JS bundle ≤ 500 KB gzipped; SignalR dashboard updates visible
< 1 s after a judge submits; offline sheet save < 100 ms. Budgets are verified before a story is
considered done; regressions block merge.

**Rationale**: Live events cannot pause for a slow dashboard, and judge devices at a venue cannot
be assumed to be fast or well-connected.

### X. Documentation as Part of Done

A task is not complete until its documentation is updated in the same change: API/contract docs
for endpoint changes, `quickstart.md` for setup changes, `Docs/` for product-behavior changes, and
agent guidance (`CLAUDE.md`) when commands or structure change. Architecture decisions with
non-obvious trade-offs MUST record the reasoning (in the plan or an ADR). Spec artifacts are
committed together with the implementation they describe.

**Rationale**: Undocumented behavior silently forks the source of truth that Principle I depends
on — for humans and AI agents alike.

## Technology & Architecture Constraints

The approved stack is binding:

- **Frontend**: Angular 17+ (standalone components, Signals), Feature-Sliced Design, PWA via
  `@angular/pwa`, Dexie.js (IndexedDB) for offline-first storage, Tailwind CSS (mobile-first).
- **Backend**: .NET 10 (LTS) ASP.NET Core Minimal APIs, Vertical Slice Architecture with MediatR,
  FluentValidation in the MediatR pipeline, SignalR (`CompetitionHub`) for real-time updates.
  Integration events between modules and background work inside a module use MassTransit 8.x (Apache 2.0,
  pinned to 8.5.x like MediatR 12.x for licensing) and the EF Core
  transactional outbox/inbox in one shared `messaging` context joined to each module's transaction (ADR-0045, ADR-0047). Dapr stays for secrets only; Dapr pub/sub is not adopted.
- **Message broker**: RabbitMQ (`MassTransit.RabbitMQ`, same version as MassTransit), or the PostgreSQL SQL transport
  (`MassTransit.SqlTransport.PostgreSql`), chosen per deployment with one setting (ADR-0059). Local development runs RabbitMQ in
  a container orchestrated by Aspire; the cloud uses managed CloudAMQP. Nothing may depend on a broker plugin.
  Justification (Principle V): the transport stops polling the production database, and both transports sit behind the same bus.
- **Identity**: Keycloak — OIDC Authorization Code + PKCE; backend verifies JWTs and authorizes
  via claims. Roles: `ORGANIZER`, `JUDGE`, `BREWER`.
- **Payments**: Stripe Connect with direct charges to the organizer's own account and hosted Checkout,
  through the official `Stripe.net` SDK, isolated in one building block behind an interface.
  Justification (Principle V): collecting money for third parties needs a licensed provider, and the SDK
  covers webhook signature verification, idempotency and API versioning, which are risky to write by hand.
- **Persistence**: PostgreSQL via EF Core (Npgsql), code-first migrations. Local development uses
  a containerized PostgreSQL orchestrated by Aspire; production uses Neon (managed
  Postgres-as-a-service) — see Deployment below.
- **Local orchestration**: .NET Aspire — a single AppHost project orchestrates PostgreSQL,
  Keycloak, the backend API, the frontend, and the mail sink with one command; a ServiceDefaults
  project injects OpenTelemetry, health checks, and resilience defaults into every service.
- **Containerization**: every runtime component ships as a multi-stage Docker image (backend:
  .NET SDK build → ASP.NET runtime; frontend: Node build → Nginx Alpine serving static files);
  images MUST NOT contain secrets or environment-specific configuration.
- **Deployment**: one of two cloud targets, chosen per deployment (a run never deploys both),
  each provisioned declaratively with Terraform (HCL) in its own environment roots (`infra/<cloud>/environments/<env>`,
  composing that cloud's modules, ADR-0046) with one remote state per environment. A build step (CI, or `docker build`/
  `docker push`) publishes images to Docker Hub ahead of `terraform apply` (no registry is
  provisioned; private repositories are pulled with an access token injected as a registry
  secret). PostgreSQL is hosted externally on Neon and RabbitMQ on CloudAMQP on both targets. Every deployed resource is
  named `birrapoint-<environment>-<resource acronym>` (default environment `PROD`).
  - **Azure**: Azure Container Apps. One ACA environment hosting the frontend (public ingress) and
    the backend API as two Container Apps, Keycloak as a third. Secrets live in Azure Key Vault;
    every Container App runs with a system-assigned managed identity holding read-only access to
    the vault.
  - **AWS**: ECS Fargate in a dedicated VPC, frontend and Keycloak published through an ALB
    fronted by CloudFront (HTTPS), the API internal and reached through a private service-discovery DNS name (Cloud Map).
    Secrets live in AWS Secrets Manager; the API and Keycloak each have an IAM task role limited to
    reading its own secrets.
  - **Both**: apps read their secrets at runtime through a Dapr secret store component (Dapr
    sidecar), never as platform secrets or settings, never baked into an image or committed to
    the repo. The only exception is the registry pull token, which the platform needs before any
    container starts.
  Terraform state MUST live in a remote backend (HCP Terraform, one workspace per target and
  environment), never committed to the repo.

Deviations from this stack require a constitution amendment, not a per-feature decision.
Offline-first is an architectural property, not a feature: judge-facing evaluation flows MUST
function without connectivity and sync silently on reconnection.

## Development Workflow & Quality Gates

- Feature flow: GitHub issue (template `.github/ISSUE_TEMPLATE/feature.yml`, project board) →
  `/speckit-specify` → `/speckit-clarify` → spec approval → `/speckit-plan` → `/speckit-tasks` →
  tollgate approval → implementation → PR that closes the issue (orchestrated by `/deliver`). The plan's Constitution Check gate MUST pass before design
  and be re-checked after it.
- Work happens on feature branches with small, reviewable commits; spec artifacts are committed
  with the implementation.
- Definition of done for every story: tests written first and passing, lint/type checks and build
  green, accessibility checks passed, performance budget respected, documentation updated.
- Code review verifies constitutional compliance; unjustified violations block merge. Justified
  exceptions live in the plan's Complexity Tracking table.

## Governance

This constitution supersedes all other development practices in this repository. Where CLAUDE.md,
templates, or prior docs conflict with it, the constitution wins and the conflicting artifact MUST
be updated.

- **Amendments**: proposed via pull request that states the change, its rationale, and its
  migration impact; the Sync Impact Report at the top of this file is updated and dependent
  templates are propagated in the same change.
- **Versioning**: semantic versioning. MAJOR — principle removals or incompatible redefinitions;
  MINOR — new principles or materially expanded guidance; PATCH — clarifications and wording.
- **Compliance review**: every plan runs the Constitution Check gate; every PR review confirms the
  Definition of Done above. Runtime development guidance for agents lives in `CLAUDE.md` and must
  stay consistent with this document.

**Version**: 1.10.0 | **Ratified**: 2026-07-06 | **Last Amended**: 2027-01-01

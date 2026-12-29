# Phase 0 Research: BirraPoint MVP

**Date**: 2026-07-06 | **Plan**: [plan.md](./plan.md)

All Technical Context unknowns are resolved below. Format per decision: Decision / Rationale /
Alternatives considered.

## R-01: .NET version — 10 (LTS)

- **Decision**: .NET 10 with C# 14.
- **Rationale**: Current LTS, supported to 2028-11; .NET 9 (STS) is already out of support and
  .NET 8 (LTS) reaches end of support 2026-11 — too close to launch. Ratified in constitution
  v1.1.0.
- **Alternatives considered**: .NET 8 (LTS but EOL 2026-11); .NET 9 (out of support as of
  2026-05).

## R-02: Angular version — 20.x

- **Decision**: Angular 20 (latest stable satisfying the "17+" constraint at scaffold time).
- **Rationale**: Standalone components and Signals are stable defaults; long remaining support
  window; `@angular/pwa` and CDK fully supported.
- **Alternatives considered**: Pinning 17 — older, no benefit; whatever-is-latest floating —
  rejected, plans must pin versions for reproducibility.

## R-03: MediatR — pin 12.x (Apache-2.0)

- **Decision**: MediatR 12.5.x.
- **Rationale**: The constitution names MediatR for slice orchestration. Versions ≥ 13 moved to a
  commercial license; 12.x is the last fully open line, sufficient for request/handler +
  pipeline-behavior usage (validation behavior, logging).
- **Alternatives considered**: MediatR 13+ (license cost unjustified for MVP); Wolverine
  (heavier, unneeded messaging features); hand-rolled mediator (reinventing a wheel the
  constitution already standardized on).

## R-04: Excel parsing — ClosedXML

**Superseded (ADR-0056)**: the beer import is removed. Brewers register their own beers.

- **Decision**: ClosedXML (MIT) for `.xlsx` row-by-row reading in the Import slice.
- **Rationale**: Free, no COM interop, streaming-friendly for ≤ ~500-row files, actively
  maintained. Named in the approved stack input.
- **Alternatives considered**: EPPlus (commercial license since v5); NPOI (clunkier API);
  OpenXML SDK raw (too low-level for the schedule).

## R-05: PDF generation — QuestPDF Community

- **Decision**: QuestPDF, Community license.
- **Rationale**: Code-first fluent layout suits generated score sheets; Community license is free
  for organizations under $1M revenue — BirraPoint MVP qualifies. Named in the approved stack.
- **Alternatives considered**: iText (AGPL/commercial); wkhtmltopdf (unmaintained, process
  dependency); browser-side printing (cannot run in the background dispatch job).

## R-06: Background dispatch — hosted worker + DB-persisted job queue

- **Decision**: A .NET `BackgroundService` consuming a `DispatchJob` table (PostgreSQL) fed by the
  Dispatch slice; in-process `System.Threading.Channels` for wake-up signaling. Job types:
  `GeneratePdfs`, `BundleZip`, `SendResultEmail`, `SendInvitation`. Jobs are idempotent and
  resumed on startup (any `Pending`/`Running` job re-queues).
  **Update (ADR-0024)**: the single-consumer assumption is lifted — jobs are claimed with
  `FOR UPDATE SKIP LOCKED` plus a lease (`LeaseOwner`/`LeaseExpiresAt`); only `Running` jobs with an
  expired lease (or a stale null lease from a pre-lease revision) are recovered, so overlapping API revisions cannot double-process a job.
- **Rationale**: FR-036 requires background PDF generation without blocking; the constitution
  (KISS, minimal deps) rules out a broker for an MVP hosting a single live event. DB persistence
  gives restart-safety, retry counts, and per-recipient status (FR-041) for free with EF Core.
- **Alternatives considered**: Hangfire (extra dependency + dashboard surface for marginal gain);
  Azure Storage Queues/Service Bus (cloud lock-in, breaks local Docker story); fire-and-forget
  `Task.Run` (loses jobs on restart — unacceptable for result dispatch).

## R-07: Idempotent evaluation sync

- **Decision**: Client sends `X-Idempotency-Key` = `{competitionId}:{tableId}:{judgeId}:{entryId}`
  (deterministic, matching BR-04). Server enforces a unique index on `(JudgeId, BeerEntryId)`;
  a replay returns `200 OK` with the stored evaluation instead of `201 Created`. No generic
  idempotency-key store needed because the key is fully derivable from the resource identity.
- **Rationale**: Satisfies FR-029 with one unique constraint; deterministic keys mean offline
  retries across app restarts still dedupe.
- **Alternatives considered**: Random-GUID idempotency keys + key store (extra table and TTL
  logic for zero benefit given natural uniqueness); UPSERT semantics (would silently overwrite,
  violating the locked-on-submit rule from Clarification Q2).

## R-08: Offline engine — Dexie outbox + `online` event replay

- **Decision**: Two Dexie stores: `drafts` (keyed `entryId`, written ≤300 ms after each change)
  and `outbox` (submitted-but-unsynced evaluations). A `SyncService` (Angular, DI singleton)
  replays the outbox on `window: online`, on app start, and after each successful submit;
  exponential backoff on 5xx; item removed on 2xx or on 4xx that proves server-side existence
  (replay 200) or permanent rejection (table closed → surfaced to user per edge case).
- **Rationale**: Matches the approved stack input, which explicitly avoids the Background Sync
  API for compatibility (notably iOS Safari). Draft persistence and outbox survive app restarts
  (SC-003).
- **Alternatives considered**: Service Worker Background Sync API (unsupported on iOS Safari —
  judges bring their own devices); localStorage (synchronous, size limits, no indexing);
  full CRDT sync (massively over-engineered for append-mostly evaluations).

## R-09: Real-time — SignalR `CompetitionHub` with role-scoped groups

- **Decision**: Single hub `CompetitionHub` (constitutional name; supersedes the `LiveProgressHub`
  name that appeared in early acceptance-criteria input). Groups:
  `competition:{id}:organizers` (join guarded by `ORGANIZER` role) and `table:{tableId}` (join
  guarded by table membership). Server-to-client events only; all mutations go through REST.
  JWT auth via `access_token` query param on the WebSocket handshake (standard SignalR pattern).
- **Rationale**: Group-per-audience keeps anonymity guarantees enforceable — judge-group payloads
  are built from blind DTOs only. REST-only mutations keep contract-first (Principle VI) intact.
- **Alternatives considered**: Two hubs (organizer/judge) — more surface, no isolation benefit
  groups don't already give; WebSocket raw / SSE — reinvents SignalR features (reconnect, groups).

## R-10: Judge provisioning & invitations — Keycloak Admin API + app-side SMTP

**Superseded (ADR-0055)**: the API no longer creates accounts, temporary passwords or invitations. Judges come only from accepted applications.

- **Decision**: The Judges slice calls the Keycloak Admin REST API (service account with
  `manage-users`) to create users with a generated temporary password and required action
  `UPDATE_PASSWORD`. Invitation emails (branded, with credentials and competition context) are
  sent by the backend via MailKit/SMTP and tracked per recipient (FR-014/FR-041). Local dev uses
  Mailpit; production uses any SMTP relay via configuration.
- **Rationale**: Keycloak owns credentials and the forced-change flow (AC-1.1.2) natively;
  app-side email gives delivery status visibility and retries the spec requires, which Keycloak's
  built-in `execute-actions-email` does not expose.
- **Alternatives considered**: Keycloak `execute-actions-email` (no per-recipient status/retry
  control, unbranded); building password flows in-app (violates Principle VII — Keycloak-only
  auth).

## R-11: Frontend OIDC — `keycloak-angular` + `keycloak-js`

- **Decision**: `keycloak-angular` (with the official `keycloak-js` adapter), Authorization Code
  + PKCE, silent token refresh; route guards map realm roles to `/organizer/**` and `/judge/**`
  route trees.
- **Rationale**: Official adapter semantics (login redirects, required-action handling — the
  forced password change simply happens inside the Keycloak-hosted flow, satisfying AC-1.1.2's
  no-bypass requirement because the app never receives tokens until actions complete).
- **Alternatives considered**: `angular-auth-oidc-client` (fine generically, but required-action
  behavior is exactly the Keycloak-specific part we need first-class); hand-rolled OIDC
  (security-sensitive wheel reinvention).

## R-12: BJCP 2021 catalog — seeded read-only reference data

- **Decision**: Ship the BJCP 2021 style list (category number/name, style code/name) as a JSON
  resource seeded through an EF Core migration; exposed via `GET /api/v1/styles`; never mutated
  at runtime.
- **Rationale**: FR-012 requires a preloaded master catalog; seeding via migration keeps every
  environment identical and testable.
- **Alternatives considered**: Fetching from bjcp.org at runtime (availability/licensing risk,
  breaks offline dev); manual SQL script (bypasses migration history).

## R-13: Testing stack

- **Decision**: Backend — xUnit; slice handler/validator unit tests; integration/contract tests
  with `WebApplicationFactory` + Testcontainers-for-.NET (real PostgreSQL), auth via test JWT
  issuer. Frontend — Jest via `jest-preset-angular` (Karma is deprecated); Playwright E2E with
  offline-network simulation (context.setOffline) and `@axe-core/playwright` for WCAG checks.
- **Rationale**: Testcontainers exercises real Npgsql/EF behavior (unique constraints, jsonb) that
  in-memory providers fake; Playwright's network control is the only realistic way to test the
  offline engine end to end (SC-002); axe automates Principle VIII gates.
- **Alternatives considered**: EF InMemory provider (lies about relational behavior); Karma/
  Jasmine (deprecated); Cypress (weaker multi-tab/offline control than Playwright).

## R-14: PDF sheet content & anonymity boundary

- **Decision**: Participant-facing PDFs include: competition name, blind code, style, per-section
  scores and comments, total, consolidated (mean) score, and the evaluating judge's display name
  (standard BJCP scoresheet practice). Judge-facing surfaces still never show entrant data;
  entrant-facing PDFs revealing judge names is a one-way disclosure that does not violate BR-01.
- **Rationale**: Brewers get actionable feedback and judges are accountable — mirrors paper BJCP
  score sheets; BR-01 protects entrant identity from judges, not judge identity from entrants.
- **Alternatives considered**: Anonymous judge sheets (reduces feedback credibility, diverges
  from BJCP convention; can be revisited post-MVP if judges object).

## R-15: API versioning & error shape

- **Decision**: URL-versioned base path `/api/v1`; every error is RFC 7807 `application/problem+json`
  with stable `type` slugs (e.g. `urn:birrapoint:conflict-of-interest`,
  `urn:birrapoint:table-closed`, `urn:birrapoint:discrepancy-open`, `urn:birrapoint:invalid-state-transition`).
  Domain conflicts use HTTP 409; validation failures use 400 with field errors; state-gate
  violations use 409.
- **Rationale**: Principle VI mandates ProblemDetails and versioned, contract-first changes;
  stable `type` URNs let the frontend switch on machine-readable causes (e.g., showing the COI
  dialog vs. a generic toast).
- **Alternatives considered**: Header versioning (harder to exercise from curl/docs); ad-hoc error
  JSON (violates constitution).

## R-16: Local orchestration — .NET Aspire *(added 2026-07-07)*

- **Decision**: `BirraPoint.AppHost` orchestrates the entire local topology (PostgreSQL, Keycloak
  with realm import, Mailpit, the API, and the Angular frontend as an npm resource);
  `BirraPoint.ServiceDefaults` injects OpenTelemetry, health checks, and resilience defaults into
  every .NET service. One command starts everything (FR-044); the Aspire dashboard provides
  logs/traces/health (FR-048).
- **Rationale**: Constitution v1.2.0 (amendment sourced from spec Clarifications 2026-07-07 Q1)
  replaced Docker Compose: one orchestrator, dev/prod topology parity. (The AppHost model no
  longer drives generated deployment manifests as of the R-17 update below — Terraform is
  hand-authored — but local topology parity is unaffected.)
- **Alternatives considered**: Docker Compose (superseded by amendment — second topology
  definition would drift); Tilt/Skaffold (Kubernetes-shaped, wrong target).

## R-17: Deployment — Terraform to Azure Container Apps *(added 2026-07-07, superseded 2026-09-23)*

- **Decision**: `infra/terraform/` provisions the ACA environment and container apps for
  frontend (public ingress), backend, and Keycloak. A build/push step (CI) publishes images to
  Docker Hub ahead of `terraform apply` — no registry is provisioned (user decision 2026-09-24,
  constitution v1.3.1) — since Terraform — unlike `azd up` — does not build images itself. Remote
  state lives in HCP Terraform with the workspace in Local execution mode (FR-045/046, ADR-0022).
- **Rationale**: Constitution v1.3.0 fixes the target (user decision 2026-09-23, superseding the
  original Bicep/azd choice below) — Terraform's broader provider ecosystem lets the same tool
  also provision the Neon database (R-18), rather than splitting IaC across two tools.
- **Alternatives considered**: Bicep + azd (the original v1.2.0 decision — single-command
  `azd up` was simpler but coupled deployment to Aspire's manifest generation and couldn't reach
  Neon); hand-rolled GitHub Actions pipeline first (post-MVP concern — Terraform works from a
  workstation and from CI equally).
- **Update 2026-09-26 (FR-064)**: the GitHub Actions deferral above is lifted. Image
  publication and deployment move to three GitHub Actions pipelines — integration (`ci.yml`:
  gates, then `latest` images on `main`), release (`release.yml`: immutable semver images in
  separate `*-release` Docker Hub repositories, version read from `version.txt`), and deploy
  (`deploy.yml`: approval-gated, runs `terraform init` + `apply` for a released version via
  Azure OIDC). `terraform apply` is the single deploy entry point, from a workstation or from CI
  (ADR-0022; the former `deploy.ps1` is removed). Since ADR-0023 the Azure stack
  lives in `infra/azure/` and the deploy workflow is `deploy-azure.yml`.
- **Superseded decision (v1.2.0, kept for audit trail)**: `azure.yaml` + `infra/bicep/`
  (generated/extended from the AppHost model) so that a single `azd up` built the multi-stage
  images, pushed to Azure Container Registry, provisioned the ACA environment, and deployed
  frontend, backend, and Keycloak.

## R-18: Production PostgreSQL — Neon (managed Postgres-as-a-service) *(added 2026-07-07, superseded 2026-09-23)*

- **Decision**: Production PostgreSQL is a Neon project/branch, reached over its pooled connection
  string, injected into the backend Container App as a secret (FR-047). No in-environment
  container, no self-managed backup job — Neon's own point-in-time recovery is the restore path,
  documented in `Docs/deployment/azure.md` in place of the old
  `infra/backup/RESTORE.md`.
- **Rationale**: User decision 2026-09-23, superseding the original v1.2.0 choice below —
  offloads backup/PITR/HA to a managed service instead of a hand-rolled `pg_dump` job, at the cost
  of a second provider in the topology (mitigated by Terraform, R-17, provisioning both).
- **Alternatives considered**: Azure PostgreSQL Flexible Server (closer to a single-vendor
  topology, but the user specifically chose Neon); keeping the original in-environment container
  (rejected — the whole point of this amendment was to stop maintaining a bespoke backup/restore
  procedure).
- **Superseded decision (v1.2.0, kept for audit trail)**: PostgreSQL ran as a container app in the
  ACA environment with persistent volume storage (Azure Files); a scheduled ACA job ran `pg_dump`
  exports to Azure Blob Storage, with the restore procedure documented in `infra/backup/`. Chosen
  then for lowest cost and single-command (`azd up`) topology; Neon/Supabase were explicitly
  declined at the time as splitting the topology across providers.

## R-19: Production Keycloak — container app in the same ACA environment, database on Neon *(added 2026-07-07, updated 2026-09-23)*

- **Decision**: Keycloak as a container app beside backend/frontend, realm imported at startup
  from `infra/keycloak/birrapoint-realm.json`, persistence in a dedicated database on the same
  Neon project used by the backend (a second Neon database/branch, not the same schema);
  public ingress for login flows.
- **Rationale**: User decision (Clarifications 2026-07-07 Q3) — keeps deployment single-command
  and OIDC configuration shape identical between local Aspire and production. Updated 2026-09-23:
  Keycloak's database moves from the (now-removed) in-environment PostgreSQL container to Neon,
  following R-18 — no other change to this decision.
- **Alternatives considered**: External managed Keycloak (extra vendor, breaks single-command
  provisioning); Microsoft Entra External ID (re-plan of US1/US4 and a constitution rewrite).

## R-20: Judge roster import & deferred notification — split account provisioning from email dispatch *(added 2026-08-02, User Story 14 / FR-055–FR-059)*

**Superseded (ADR-0055)**: the roster import, account provisioning and judge notification are removed. Judges come only from accepted applications.

- **Decision**: No new dependency. Reuses R-04 (ClosedXML) verbatim for the judge-roster `.xlsx`
  and R-10 (Keycloak Admin API + MailKit) verbatim for account creation and email — but splits
  R-10's previously-combined "create account + send email" step into two independently-triggered
  background jobs:
  - **`ProvisionJudgeAccount`** (new `DispatchJobType`): calls the existing
    `IKeycloakAdminClient.EnsureUserWithTemporaryPasswordAsync(email)` and discards the returned
    password. Enqueued after commit whenever a `Judge` row is created — both by judge-roster
    consolidation (FR-057) and, per the Session 2026-08-02 clarification unifying the two
    provisioning paths, by the existing email-list flow (FR-014) — instead of today's immediate
    `SendInvitation` enqueue.
  - **`SendInvitation`** (existing `DispatchJobType`, handler unchanged): calls the *same*
    `EnsureUserWithTemporaryPasswordAsync` again (creates-or-finds the user and always resets to a
    fresh password, per `KeycloakAdminClient.ResetPasswordAsync`'s existing behavior), then emails
    that password. Now enqueued only by the new explicit "Notify judges" action (FR-059) — one job
    per `Invitation.Status == Pending` judge in the competition — never automatically at judge
    creation.
- **`ProvisionJudgeAccount` is a no-op once the judge's invitation has left `Pending`.**
  `EnsureUserWithTemporaryPasswordAsync` is **not** safe to call an unbounded number of times — it
  always resets the live password, so a second call after a password has already been issued (or
  attempted) via `SendInvitationHandler` would lock the judge out with no recovery path, or clobber
  a password mid-delivery under a race between a backed-off provisioning retry and a
  since-completed "Notify judges" send. `ProvisionJudgeAccountHandler` therefore checks
  `Invitation.Status == Pending` immediately before calling the Keycloak client and returns without
  touching Keycloak otherwise (`Sent`/`Failed` both mean a password has already been issued or
  attempted). `ConsolidateJudgeImportCommandHandler` mirrors this at enqueue time — an `updated`
  judge whose invitation isn't `Pending` never gets a `ProvisionJudgeAccount` job in the first
  place — as a belt-and-suspenders optimization; the handler-level guard is the actual invariant,
  since `RegisterJudgesCommandHandler` also enqueues this job and has no equivalent narrowing.
- **Rationale**: splitting account creation into an eager provisioning call and a later real send
  needs no changes to `KeycloakAdminClient` or `SendInvitationHandler` beyond the `Pending`-status
  guard above. Provisioning stays a background job (not a
  synchronous call inside the `POST .../judges` or `.../consolidate` request) because a roster of
  up to ~100 judges (SC-013) making up to 100 sequential Keycloak Admin API calls inside one HTTP
  request risks the write p95 < 500 ms budget (Principle IX); the existing `DispatchWorker`/
  `DispatchRetryPolicy` (R-06) already gives this retry/backoff for free, so it's the simplest
  design that survives a transient Keycloak outage, consistent with Principle IV.
- **Judge roster row validation** (`JudgeImportRow`, mirrors `ImportRow` from R-04's Import slice)
  needs only two states, `Valid`/`Invalid` (plus terminal `Excluded`) — unlike beer-entry rows,
  there is no catalog to resolve against: BJCP rank is free-text club vocabulary (not the BJCP
  style catalog), BJCP ID is an opaque identifier (formats observed: `E####`, bare numeric, and the
  literal placeholder `Pte` for "not yet assigned" — stored verbatim, never parsed/validated), and
  preferred category is informational free text, not cross-checked against this competition's own
  `CompetitionCategory` names (Assumptions, spec.md). Only name and email are required.
- **Free-text preferences are never interpreted as markup.** The source spreadsheets observed in
  the wild contain literal `<br>` text (copy-pasted from elsewhere) inside preference cells — this
  MUST render as literal text to the organizer, never be parsed/injected as HTML, consistent with
  Principle VII (no unsanitized `innerHTML`-equivalent rendering of user-supplied text — see the
  unrelated `bp-alert` icon sanitizer finding from the PR #29 review for why this class of mistake
  is worth naming explicitly here).
- **Alternatives considered**: synchronous Keycloak provisioning inside the consolidation request
  (rejected — performance budget risk at roster scale, no retry on transient failure); persisting
  the account-creation-time temporary password to reuse verbatim at notify-time (rejected — would
  be the first place in the codebase to persist a plaintext credential, contradicting R-10's
  explicit design; a second password-reset call is free or cheap and keeps the current "never
  persisted" invariant intact); validating BJCP rank/preferred-category against a fixed vocabulary
  or this competition's FR-052 categories (rejected — no such master list exists for BJCP rank
  outside individual clubs' own conventions, and FR-052 category cross-checking was explicitly
  deferred in spec.md Assumptions; both are reasonable future follow-ups, not MVP scope).

## R-21: AWS deployment target — ECS Fargate as an alternative to Azure *(added 2026-10-04)*

Numbered R-21 because R-20 was already taken by the judge-roster decision.

- **Decision**: BirraPoint deploys to Azure (R-17) **or** AWS; a run never deploys both. The AWS
  root is `infra/aws/environments/prod` (modules in `infra/aws/modules`, ADR-0046):
  - ECS Fargate in a dedicated VPC with 2 public subnets and no NAT gateway; tasks get a public IP
    only for egress (Docker Hub, Neon); security groups admit inbound traffic only from the ALB.
  - The API is internal (no ALB target group) and exactly 1 replica; the web nginx reaches it via
    ECS Service Connect (`api.birrapoint.local`).
  - HTTPS: two CloudFront distributions (web, Keycloak) on `*.cloudfront.net` with free
    certificates, WebSockets, caching disabled. The ALB admits only CloudFront (managed
    origin-facing prefix list) and routes web vs Keycloak by a secret origin custom header.
  - Secrets: AWS Secrets Manager (`recovery_window_in_days = 0`, so redeploys do not collide),
    read through a Dapr sidecar in the API and Keycloak tasks only (`secretstores.aws.secretmanager`;
    an init container writes the component YAML into a shared volume; the web reads no secrets,
    as on Azure); the API and Keycloak each have an IAM task role with `GetSecretValue` on their
    own secrets only. Same mechanism as Azure (ADR-0021), so the images stay unchanged.
  - Logs in CloudWatch; Neon unchanged (one project per deployment, `aws-eu-central-1`); naming
    `birrapoint-<env>-<acronym>`.
  - Independence: own teardown, Pester tests, `terraform test`, HCP workspace (Local execution),
    `environments/<env>.tfvars`, workflow `deploy-aws.yml` (AWS OIDC role,
    `aws ecs wait services-stable` health gate) and GitHub environment `aws-production`.
- **Rationale**: user decision 2026-10-04. Fargate runs the existing images and supports
  WebSockets (SignalR). CloudFront gives HTTPS without owning a domain. Dapr keeps secret access
  identical on both clouds. No NAT gateway avoids ~32 USD/month per NAT. Rough cost 85–100
  USD/month (ALB ~18, Fargate incl. 2 daprd sidecars ~55, public IPv4 ~15, CloudFront ~0); Azure
  ACA is cheaper.
- **Alternatives considered**: App Runner (rejected: no WebSockets); EKS (rejected: cost and
  operational complexity); own domain + ACM (rejected for now: no domain available, CloudFront
  covers HTTPS); ECS native secrets injection (considered, rejected for parity with Azure's Dapr
  model and so apps never receive secrets as task settings); private subnets + NAT (rejected:
  cost).

**Update 2026-10-04 (AWS target, ADR-0023)** — implementation refinements, not a change of decision:

- **Web→API discovery**: a Cloud Map private DNS namespace (`api.birrapoint-<env>.local`, ECS service discovery A records) replaces ECS Service Connect. The web nginx resolves `API_UPSTREAM` per request through `resolver`, which ignores `/etc/hosts`, where Service Connect publishes its names.
- **HTTPS behind CloudFront**: CloudFront→ALB is HTTP and the ALB overwrites `X-Forwarded-Proto` with `http`. CloudFront therefore adds `Forwarded: proto=https` (the ALB leaves it untouched); Keycloak runs with `KC_PROXY_HEADERS=forwarded` and `KC_HOSTNAME` = the full https CloudFront URL. To verify on the first real apply. The API still sees forwarded proto `http`, so ASP.NET's `UseHsts` would skip the header: CloudFront adds `Strict-Transport-Security` through a response headers policy on both distributions (PR #62 review M1). Origin read timeout 60 s (CloudFront maximum without a quota increase).
- **One environment per AWS account and region**: `secretstores.aws.secretmanager` reads exact secret names (no prefix lookup), so names cannot be namespaced per environment.
- **daprd 1.16 listens on 127.0.0.1 only**; the init container and app reach it over the task's loopback.
- **API rollouts stop the old task first** (deployment minimum 0% / maximum 100%) because of the single SignalR and job consumer: each API deploy causes a short outage.

## Dependency justification summary (Principle V gate)

| Dependency | Slice | Why the stack can't already do it |
|------------|-------|-----------------------------------|
| QuestPDF | Dispatch | BCL has no PDF layout engine |
| MailKit | Judges/Dispatch | `System.Net.Mail.SmtpClient` is deprecated by Microsoft guidance |
| Testcontainers | Tests | Real PostgreSQL behavior in CI without manual setup |
| keycloak-angular/keycloak-js | Frontend core | OIDC + Keycloak required-actions handling |
| @microsoft/signalr | Frontend core | SignalR wire protocol client |
| Dexie.js | Frontend core | Named in constitution (IndexedDB ergonomics) |
| jest-preset-angular, Playwright, @axe-core/playwright | Tests | Deprecated Karma replacement; offline + a11y E2E |

Everything else (`MediatR`, `FluentValidation`, EF Core/Npgsql, SignalR, Tailwind, CDK,
`@angular/pwa`, .NET Aspire AppHost/ServiceDefaults, Docker, Terraform, Neon) is already mandated
by the constitution's Technology Constraints (v1.3.0).

## R-22: BuildingBlocks phase 2 — design unknowns *(added 2026-11-06, ADR-0037)*

Pure refactor: no requirement, contract, schema or behaviour changes. The ADR-0035 rules apply to
every block (no BirraPoint reference, asserted by tests; `net10.0` literal; host-agnostic tests).

- **(a) Jobs claim SQL without hard-coded names** — *Decision*: build the claim and recovery
  queries with `FromSqlRaw`, taking the schema, table and column names from the EF model
  (`IEntityType.GetTableName()`/`GetSchema()`, `IProperty.GetColumnName(StoreObjectIdentifier.Table(...))`),
  quoted as PostgreSQL identifiers, with every value (`Pending`, now, limit) as a `DbParameter`.
  *Rationale*: identifiers cannot be SQL parameters, and the host owns the names (BirraPoint keeps
  `"DispatchJobs"` and `"CompetitionId"`); model metadata is trusted input, not user input, which
  is the case EF documents for `FromSqlRaw`. EF10's raw-SQL concatenation analyzer warning is
  suppressed at that one call with this justification. *Alternatives*: fixed names in the block
  (forces every host to the same table); a stored procedure (schema object outside the model).
- **(b) Moving `DispatchJob` to the block without a migration** — *Decision*: the block owns the
  entity type; BirraPoint maps it to the same table, columns, lengths, indexes and FK through
  `ApplyJobs(configure)`. The relational model is unchanged, so `dotnet ef migrations add` must
  produce empty `Up`/`Down` (only the snapshot's entity type name changes); the PR keeps no
  migration file. *Rationale*: EF diffs tables and columns, not CLR types; the same move of
  `AuditLog` into `BuildingBlocks.Audit` produced only the intended `DropColumn`s.
  *Alternatives*: neutral table/column names (needs a rename migration and a careful deploy;
  rejected with the user, ADR-0037).
- **(c) Job type and status** — *Decision*: `Type` becomes a string in the block (already stored as
  the enum name, max 30 chars); BirraPoint keeps `DispatchJobType` and passes `nameof`-equivalent
  names, so stored values and the `DispatchProgress` payload are unchanged. Status stays an enum in
  the block with the same names (`Pending`, `Running`, `Completed`, `Failed`), stored as strings.
  `CreatedAt`/`UpdatedAt` are stamped by the block itself, not by BirraPoint's `ITimestamped`.
- **(d) Progress notification** — *Decision*: `IJobObserver.OnStateChangedAsync(job)` (default
  no-op), called after each persisted state change and isolated from the outcome (a failing
  observer is logged, never reverts the job), exactly as `PublishProgressSafelyAsync` behaves today.
  BirraPoint's implementation publishes `DispatchProgress` to the organizers group.
- **(e) Keycloak admin client tests** — *Decision*: `Testcontainers.Keycloak` 4.15.0 (same version
  line as the pinned `Testcontainers` 4.15.0), test-only, importing a minimal realm with a
  confidential admin client and one test realm role. *Rationale*: the client's value is its exact
  Admin REST calls (find by email, create, reset password with `temporary`, role mapping,
  `UPDATE_PASSWORD` detection); a fake HTTP handler would test our assumptions, not Keycloak.
  *Alternatives*: generic `Testcontainers` container (more setup code for the same image);
  mocked `HttpMessageHandler` (rejected as above).
- **(f) Exception-to-ProblemDetails order** — *Decision*: `IExceptionHandler`s run in registration
  order; the block registers mapped handlers first and the catch-all 500 last, and exposes one
  `AddProblemDetailsMapping` entry point so hosts can't register them out of order. BirraPoint maps
  `DomainException` through its catalog; the existing handler tests and the error-catalog contract
  tests are the guard that responses don't change.
- **(g) Block-to-block reference** — *Decision*: `BuildingBlocks.Validation.MediatR` references
  `BuildingBlocks.ProblemDetails` to register its 400 mapping; no other block references another.
  The independence tests allow references to `BuildingBlocks.*` only, never `BirraPoint.*`.
- **(h) Shared test helpers** — *Decision*: each block test project keeps its own small
  `BlockProjectFile` helper (as Audit/EmailSender do) instead of a shared test library.
  *Rationale*: blocks must be movable to another repository one by one; a shared test project would
  couple them. The duplication is ~20 lines per project.

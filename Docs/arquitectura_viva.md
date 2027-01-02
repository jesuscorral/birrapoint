# Living Architecture — BirraPoint

> The **current** state of the system. Update it at the close of every feature (CLAUDE.md, workflow
> step 6). It describes what exists, not how it got there: history lives in git and PRs, decisions
> with trade-offs in `Docs/adrs/`, the approved design in `specs/001-birrapoint-mvp/`.

**Last updated:** 2027-01-02

## Status

- **Functional scope complete**: user stories US1–US14 (US3 retired, ADR-0056; US4 and US14 retired, ADR-0055) are implemented, each with unit,
  contract/integration and E2E coverage (`quickstart.md` scenarios). Publishing and the public competition
  pages (US46–US48), the role granted by the sign-up path (US49–US51), judge applications (US54–US56) and brewer beer
  registration, free competitions only (US57–US59), judge allergy declarations (US60–US61) and "Mis cervezas" (US62–US64) are implemented too. An organizer can connect a
  Stripe account (US65–US67), charge per beer (US68–US71) and have payments confirmed, expired or marked to be returned by
  Stripe's notifications (US72–US74). Judges come only from accepted applications and the organizer shares the
  competition's link with them (US75–US76). Beers come only from brewers'
  registrations, which the organizer lists and shares the link for (US77–US78). The organizer sees every entry with its status and
  payment and downloads them as `.xlsx` (US79–US80). A judge or brewer can erase their personal data (US81–US83,
  ADR-0058). During the evaluation the organizer follows the progress by table, beer and judge and reads what each judge
  wrote (US89–US91). None of it has run against real Stripe (see Known gaps).
- **MVP complete**; new work is tracked as GitHub issues and specified per feature under
  `specs/<issue-number>-<slug>/` (spec-driven from the issue). `specs/001-birrapoint-mvp/` stays as
  the baseline spec.
- **Two cloud targets, one per deployment** (ADR-0023): Azure Container Apps is implemented under
  `infra/azure/`; AWS is implemented under `infra/aws/` (Terraform, `deploy-aws.yml`, `infra/aws/scripts/teardown.ps1`), deployable and tear-downable, but not yet applied to a real account (first-apply risks below).
- **Not yet deployed to a real Azure subscription.** The whole Azure path (Terraform,
  `deploy-azure.yml`, `infra/azure/scripts/teardown.ps1`) is implemented and unit-tested but unvalidated
  end to end.

## Topology

### Local (.NET Aspire — `dotnet run --project src/Aspire/BirraPoint.AppHost`)

| Resource | Implementation | Endpoint | Notes |
|---|---|---|---|
| `postgres` (`db`, `keycloakdb`) | `postgres:16`, persistent volume | dynamic | `db` is the app database; `keycloakdb` is Keycloak's store (ADR-0013) |
| `keycloak` | `quay.io/keycloak/keycloak:26.2` via `AddContainer` (ADR-0001) | :8081 | realm `birrapoint` imported from `infra/keycloak/` (`IGNORE_EXISTING`); login theme bind-mounted; seeded `organizer`/`organizer` account |
| `mailpit` | CommunityToolkit integration | UI :8025, SMTP dynamic | application, entry, refund and result emails, and Keycloak's own |
| `rabbitmq` | `Aspire.Hosting.RabbitMQ` with the management plugin, persistent volume (ADR-0059) | console from the Aspire dashboard | message transport of the local stack; not started with `Messaging__Transport__Type=Postgres` |
| `api` | `BirraPoint.Host` via `AddDotnetProject` (by path, no project reference; Aspire builds it on start) | :5121 / :7075 | env: `Keycloak__*`, `Smtp__*`, `Frontend__BaseUrl`, plus `Stripe__SecretKey`/`Stripe__WebhookSecret` only when the matching AppHost user secrets are set, and `Payments__Provider` only when `Payments:Provider` is set, and `ConnectionStrings__rabbitmq` with `Messaging__Transport__Type=RabbitMq` while `rabbitmq` runs; migrates on startup in Development |
| `frontend` | `npm start` via `AddJavaScriptApp` | :4200 | serves `public/config.json` |

**Troubleshooting.** "Can't log in / data gone" is almost always a Keycloak credential problem,
not data loss: check the `db` database directly first. A recreated Keycloak user gets a new `sub`;
rows keyed by the old one (`Organizers.KeycloakUserId`, `Competitions.CreatedByUserId`,
`Judges.KeycloakUserId`) must be re-pointed by hand. Dropping the `keycloak` database forces a
realm re-import and deletes every user created since the seed.

**Versions (ADR-0060).** `Aspire.Hosting.AppHost`/`Dotnet`/`JavaScript`/`PostgreSQL`/`RabbitMQ` and `CommunityToolkit.Aspire.Hosting.MailPit` 17.0.2, on a `Microsoft.NET.Sdk` AppHost. The Aspire CLI, with DCP and the dashboard, comes from NuGet in the version of `Aspire.Hosting.AppHost` (`AspireCliInvocationMode=DnxPinned`): nothing to install. `dotnet run` hands over to `aspire run`; the console shows a summary and the details are in `~/.aspire/logs`. Default images: RabbitMQ 4.4, Mailpit v1.35.1.

**Agent diagnostics (ADR-0039).** `.mcp.json` server `aspire` runs `aspire agent mcp` (stdio, local backchannel only; reaches AppHosts on this machine, never a cloud environment). Read tools (`list_resources`, console/structured logs, traces, `doctor`, docs) are allowed; `execute_resource_command` (start/stop/restart) is in `ask` and used from the main session only. `backend-`, `frontend-` and `qa-engineer` get the read-only diagnostic tools; `/stack-status` calls `list_resources` first and falls back to docker/curl.

### Cloud (Terraform → Azure Container Apps + Neon + CloudAMQP, `infra/azure/`)

A deployment targets Azure **or** AWS, never both; each target is its own Terraform root, HCP
workspace, teardown and workflow, sharing only the Docker Hub images, `infra/keycloak` and the Neon
and CloudAMQP accounts (ADR-0023).

AWS (`infra/aws/environments/prod` + `infra/aws/modules/*`; deploy via local `terraform apply` or `deploy-aws.yml`, guide `Docs/deployment/aws.md`):

- Two CloudFront distributions (web, Keycloak) → one ALB (admits only the CloudFront prefix list plus a secret origin header; routes web vs Keycloak by that header) → ECS Fargate web / Keycloak.
- API is internal (no target group), exactly 1 replica, reached by the web through a Cloud Map private DNS namespace (`api.birrapoint-<env>.local`).
- Secrets Manager read through Dapr sidecars on API and Keycloak only; Neon for Postgres; CloudAMQP broker `birrapoint-<env>-aws-amqp`; CloudWatch logs; dedicated VPC, public subnets, no NAT. One environment per AWS account and region.
- Open risks for the first apply: security-group rule quota with the CloudFront prefix list; Keycloak honoring the `Forwarded` header; API sees forwarded proto `http` (HSTS comes from a CloudFront response headers policy); daprd on Fargate (loopback only); Cloud Map registration. Each API deploy stops the old task first (short outage).
- **AWS teardown** (`infra/aws/scripts/teardown.ps1 [-WhatIf] [-Force]`): same full wipe as Azure (`terraform destroy`, Neon project `birrapoint-<env>-aws-neon` and CloudAMQP instance `birrapoint-<env>-aws-amqp` by state id, local `.terraform`) plus a sweep of leftovers found by exact name and the `application`/`environment` tags (Secrets Manager force-delete, ECS, ALB, Cloud Map, IAM, CloudFront, VPC), then a tagging-API check. Pester tests in `infra/aws/scripts/tests/`.
- The ALB target-group health check uses `/health/live` (ADR-0025). Rationale and refinements: research R-21, ADR-0023.

Azure: every resource is named `birrapoint-<env>-<acronym>` (default env `PROD`, lower-cased;
ADR-0021).

| Resource | Implementation | Ingress | Notes |
|---|---|---|---|
| `-rg`, `-log`, `-cae` | resource group, Log Analytics (30 d), ACA environment | — | console logs → Log Analytics; OTLP export only if `OTEL_EXPORTER_OTLP_ENDPOINT` is set (none in cloud; unvalidated) |
| `-kv` | Key Vault (RBAC, soft-delete 7 d, purged on destroy) + Dapr component `secretstore` | public, RBAC-only | all app secrets; `Key Vault Secrets User` granted **per secret** to the app that uses it |
| `-web` | `birrapoint-web`: Angular build → `nginx-unprivileged` | external | writes `/config.json` from env at start; reverse-proxies `/api/` and `/hubs/` (WebSocket) to the API (ADR-0017); security headers; hashed assets cached 1 year |
| `-api` | `birrapoint-api`: `aspnet:10.0`, non-root | **internal** | exactly 1 replica (SignalR without backplane, single background consumer); Dapr sidecar loads `ConnectionStrings:db` (Neon pooled), `ConnectionStrings:dbDirect` (direct: migrations and the PostgreSQL transport), `ConnectionStrings:rabbitmq`, `Keycloak:AdminClientSecret`, `Smtp:Password`, `Stripe:*` (optional) |
| `-kc` | `birrapoint-keycloak`: optimized build + theme + production realm + Dapr secret loader | external | entrypoint loads its 5 secrets from the sidecar (≤180 s retry; exits if `API_ADMIN_CLIENT_SECRET` is missing), then `start --optimized --import-realm`; admin console disabled (`KC_FEATURES_DISABLED=admin`, `admin-api` stays on); readiness probe on `/health/live` (port 9000), liveness-only so it does not touch the DB (ADR-0025) |
| `-neon` | Neon project (`kislerdm/neon` provider), PG 16 | — | databases `birrapoint` and `keycloak` on one branch, so a PITR restores both consistently; compute autoscaling minimum 0.25 CU; Free plan = 100 CU-h/month, idle estimate about 20 CU-h with the Keycloak image set to `KC_CACHE=local`, no background pool validation and a 6 h housekeeping interval (measured on Keycloak 26.2: image defaults never let compute suspend, about 182 CU-h); live events need the Launch plan (ADR-0025, budget in "Neon compute budget" of `Docs/deployment/<cloud>.md`) |
| `-amqp` | CloudAMQP instance (`infra/shared/modules/cloudamqp`), free plan by default | `amqps` | message transport (`messaging_transport`, default `RabbitMq`; `Postgres` keeps the instance); plan, region and limits in "Message broker" of `Docs/deployment/<cloud>.md` (ADR-0059) |

**Secrets** never enter an image or the repo. Neon passwords and the broker address come from the providers; the Keycloak
bootstrap admin and API admin-client secrets from `random_password`; SMTP, the optional Stripe pair (`stripe_secret_key`, `stripe_webhook_secret`; both or neither) and the
mandatory read-only Docker Hub credentials (`dockerhub_username`/`dockerhub_token`, ADR-0027) from `terraform.tfvars` (gitignored). Everything except the Docker Hub
pull token is written to the cloud's secret store (Key Vault on Azure, Secrets Manager on AWS) and read at startup through
Dapr. The pull token is the exception: a Container Apps registry secret on Azure, a Secrets Manager secret read only by the ECS execution role on AWS. The production realm is derived at image build time from the local one: the seeded account
and local-dev secret fallbacks are stripped (the build fails if they survive), and `infra/keycloak/realm-prod.jq`
adds brute-force lockout (5 failures, temporary only, 60 s to 15 min), password policy
`length(12) and notUsername and notEmail` and `verifyEmail=true` (ADR-0026). The realm is imported
on first start only, so an existing environment needs the hardening applied via REST or a wipe.
The temporary bootstrap admin is replaced per `Docs/deployment/keycloak-admin.md` (the same runbook
enables brute-force lockout on the `master` realm, which the import cannot reach).

**Deploy** (ADR-0022): Terraform only. `terraform init` + `terraform apply -var image_namespace=<ns>
[-var release_version=X.Y.Z] [-var api_version=…]` from a workstation (`az login`, `terraform login`,
`NEON_API_KEY`, `CLOUDAMQP_APIKEY`) or from `deploy-azure.yml`. Images are plain variables: `latest` →
`<ns>/birrapoint-<c>:latest`, `X.Y.Z` → `<ns>/birrapoint-<c>-release:X.Y.Z`; a changed version
creates a new revision (rollback = apply the previous version). `latest` on an existing
environment does not re-pull; update with release versions. State is in HCP Terraform (`cloud {}`;
`TF_CLOUD_ORGANIZATION`, `TF_WORKSPACE`; workspace in Local execution mode, so plans run with the
caller's Azure identity). Every deployment starts from scratch: the realm is imported with the
right `SPA_URL`, there is no post-deploy Keycloak sync.

**Teardown** (`infra/azure/scripts/teardown.ps1 [-WhatIf] [-Force]`): always wipes everything — `terraform destroy`
including the Neon project (only the id in the state, name-checked; empty state: report only unless
`-NeonProjectId`) and the CloudAMQP instance (same rules, `-CloudAmqpInstanceId`), sweep by name, Key Vault and Log Analytics purge, local `.terraform`.
No data is kept. Idempotent, with a direct sweep fallback when the destroy fails.

**Pipelines** (`.github/workflows/`):

| Workflow | Trigger | Does |
|---|---|---|
| `ci.yml` | PR, push to `main` | backend/frontend gates (`quality-gates.yml`, reusable) and E2E smoke (`e2e.yml`, reusable) in parallel, image builds (need both); on PRs only, `vulnerable-packages` fails on High or Critical NuGet advisories (`check-vulnerable-packages.sh`; not in `release.yml`, so an advisory never blocks a release); on `main` pushes `sha-<short>` and `latest` |
| `e2e-nightly.yml` | daily 03:00 UTC, manual | full E2E suite (`full`) plus `@quarantine` tests in the non-deciding `quarantine` job (ADR-0048); measured 7.3 min for `full`, unsharded |
| `infra.yml` | `infra/**` changes | `terraform fmt`/`validate`/`test` (mocked providers), Pester (teardown, matrix azure/aws), Dapr loader test |
| `layout.yml` | PR, push to `main` (no path filter) | `check-infra-layout.sh`: no Markdown under `infra/`, no retired infra path outside `specs/` and ADR-0001..0046 (ADR-0046) |
| `workflows.yml` | `.github/**` changes | actionlint, `.github/scripts/*.test.sh` |
| `pr.yml` | PRs to `main` (`pull_request`, base branch scripts only; fork PRs are checked but not labeled) | `check-pr.sh`: Conventional Commits title, filled "What and why" of `.github/pull_request_template.md` (bots skipped); `actions/labeler` area labels (`.github/labeler.yml`) and `size/XS…XL` (`pr-size.sh`) (ADR-0036) |
| `release.yml` | manual, from `main` (ADR-0019) | builds `ref` (`main`, `hotfix/*`, `v*` tag), runs gates and E2E smoke, pushes `-release:X.Y.Z` images, tags `vX.Y.Z`, creates the GitHub Release, bumps `version.txt` on `main`; idempotent re-runs |
| `deploy-azure.yml` | manual, from `main` | validates versions, then (after `azure-production` environment approval) OIDC runs `terraform init` + `apply` in `infra/azure/environments/<env>` with the release versions; identity needs Contributor + User Access Administrator |
| `deploy-aws.yml` | manual, from `main` | same flow for `aws-production`: AWS OIDC role (`AWS_ROLE_ARN`), `terraform apply`, health gate `aws ecs wait services-stable` |

Infrastructure code layout (ADR-0046): one environment root per cloud and environment (`infra/azure/environments/prod`: providers, HCP backend, per-environment values, wiring tests) composing cloud modules (Azure: `infra/azure/modules/{platform,key-vault,container-app}`; AWS `infra/aws/environments/prod`: `infra/aws/modules/{network,alb,cloudfront,ecs-cluster,ecs-service,secrets}`) and the shared `infra/shared/modules/{neon,cloudamqp}`. Cross-module ordering (apps/services after their secrets, IAM policies and listener rules) is a `wait_for` precondition checked in CI by `.github/scripts/check-secret-ordering.sh`. `infra.yml` discovers every environment root and module with tests and runs fmt/validate/test per entry.

Infrastructure documentation lives outside `infra/` (ADR-0046): `Docs/deployment/azure.md` and `Docs/deployment/aws.md` (prerequisites, infrastructure state in HCP workspaces `birrapoint-<cloud>-<env>`, secrets and variables, GitHub Actions setup, deploy, message broker, teardown, Neon compute budget, Neon PITR restore, troubleshooting), the shared `Docs/deployment/ci-setup.md`, `Docs/deployment/keycloak-admin.md` and the login theme notes `Docs/design/keycloak-theme.md`. The environment's non-secret values are the committed `<env>.tfvars`; secrets go in a git-ignored `terraform.tfvars` or `TF_VAR_*` (no example files).

## Backend (`src/` + `tests/` at the repo root, .NET 10 / C# 14)

Solution `BirraPoint.sln` lives at the repo root next to `Directory.Build.props`,
`Directory.Packages.props`, `.editorconfig` and `.dockerignore`; the API image builds with the repo root as
context (the `.dockerignore` allowlist sends only the root build files and the .NET projects under `src/`,
not `src/Birrapoint.Web/`).
Projects: `BirraPoint.Host` (entry point), `BirraPoint.Common` (shared kernel), `BirraPoint.Contracts`, one project per module under `src/Modules/BirraPoint.<M>` (ADR-0044), `Aspire/BirraPoint.AppHost`, `Aspire/BirraPoint.ServiceDefaults`
(OpenTelemetry, health checks, HTTP resilience), `BirraPoint.Api.UnitTests`,
`BirraPoint.Api.IntegrationTests`, and reusable blocks agnostic of BirraPoint under `src/BuildingBlocks/`
(ADR-0035, ADR-0037; today `BuildingBlocks.Audit`, `BuildingBlocks.DaprSecrets`,
`BuildingBlocks.EmailSender`, `BuildingBlocks.Keycloak.Authentication` and
`BuildingBlocks.Keycloak.Admin`, `BuildingBlocks.ProblemDetails` and
`BuildingBlocks.Validation.MediatR`, `BuildingBlocks.Identity` and `BuildingBlocks.Payments`, each tested by its own
`tests/BuildingBlocks/BuildingBlocks.<X>.Tests`). Package versions are centralized in
`Directory.Packages.props` (including `$(BirraPointTargetFramework)`).

### Pipeline and cross-cutting (`BirraPoint.Host`: `Extensions/`, `Common/`, `Composition/`, `Realtime/`)

- **Startup**: `AddDaprSecrets(BirraPointSecrets.Configure)` first (`BuildingBlocks.DaprSecrets`,
  ADR-0037; only when `Dapr:SecretStore` is set). `Extensions/BirraPointSecrets.cs` lists the
  six store secrets (`ConnectionStrings--db`, `ConnectionStrings--dbDirect`,
  `Keycloak--AdminClientSecret`, optional `Smtp--Password`, `Stripe--SecretKey`, `Stripe--WebhookSecret`; names match both clouds'
  `secrets.tf`); the block waits up to 60 s for the sidecar, retries store errors 15 × 10 s (a new
  role assignment may not have propagated), then fails startup; `--` maps to `:`. Migrations run on startup in
  Development or when `Database:MigrateOnStartup=true`, over `dbDirect` when present. Outside
  Development: `UseProxyForwardedHeaders`, no HTTPS redirection (TLS ends at the cloud edge), HSTS on.
- **Client address** (`Extensions/ForwardedHeadersExtensions.cs`, ADR-0053): proto and host take the nearest
  proxy's value; `X-Forwarded-For` is read `ForwardedHeaders:ClientIpHops` entries deep (default 1; 3 in both
  clouds: Azure web ingress, nginx, API ingress; AWS CloudFront, ALB, nginx).
- **Middleware order**: exception handler → CORS (Development only, `localhost:4200`) →
  authentication → authorization → rate limiter → endpoints. Production is same-origin, no CORS.
- **Auth** (`Extensions/AuthenticationExtensions.cs`; policy names in `BirraPoint.Common/Security/Policies.cs`): JWT bearer against Keycloak through
  `AddKeycloakJwtBearer` (`BuildingBlocks.Keycloak.Authentication`, ADR-0037): audience `birrapoint-api`
  validated (ADR-0009), an internal claims transformation maps `realm_access.roles` to role claims,
  startup fails when `Keycloak:Authority` or `ApiAudience` is blank; BirraPoint keeps
  deny-by-default fallback policy + `ORGANIZER`/`JUDGE`/`BREWER` policies.
  The realm's default role holds no BirraPoint role: a new account gets one only by a sign-up path (ADR-0049). The only anonymous endpoints are `/alive`,
  `/health`, the two public competition reads, the signed `POST /webhooks/stripe`, in Development OpenAPI and, only with the simulated
  payment provider, `POST /simulated-payments/{checkoutId}/{outcome}` (`AnonymousEndpointsTests` pins them). The hub reads the token from
  `?access_token=` on `/hubs/competition` only (ADR-0006). `AddCurrentUser()` (`BuildingBlocks.Identity`,
  ADR-0037) registers the claims-only `ICurrentUser` (sub, email, email verified, name, given/family name, roles). The
  organizer resolver is internal to Organization (`src/Modules/BirraPoint.Organization/Identity/`): `OrganizerResolver` creates
  the `Organizer` row lazily on first write and links an existing row to another account by email only when the email is
  verified (`409 email-not-verified`, FR-280). Judges are found only by account (`Integration/JudgeDirectory`, FR-328).
  It takes the caller's claims; `CreateCompetitionCommand` calls
  it, other modules go through `IJudgeDirectory`/`ICompetitionAccess`.
  Ownership checks use `Competition.CreatedByUserId == sub`; misses return `404`.
- **Errors** (`BuildingBlocks.ProblemDetails`, ADR-0037): `AddProblemDetailsMapping(map => map.Map<T>(...) /
  MapProblem<T>(...))` is the single entry point. An internal handler applies the mappings in
  registration order; the catch-all `500` (no message or stack) is registered last, and repeated calls
  append mappings without adding a second fallback. Each module owns its errors
  (ADR-0038): `src/Modules/BirraPoint.<M>/Errors/{<M>Error,<M>ErrorCatalog,<M>Exception}.cs`, mapped in `<M>Module.AddServices`
  (Organization 20, Judging 9; Catalog and Publication none). The host keeps `Common/Errors/{HostError,
  HostErrorCatalog}.cs` (Validation, RateLimited), `ErrorHandlingExtensions` and the `429` writer. The
  union of the catalogs is the 30 rows of `contracts/rest-api.md` (`ErrorCatalogTests`);
  `invalid-state-transition` is declared in both Organization and Judging with identical status and title;
  `ModuleBoundaryTests` forbids modules from referencing the host errors namespace.
- **Rate limiting** (`Extensions/RateLimitingExtensions.cs`): three policies, in memory, so exact only because the
  API runs as one replica (Azure and AWS). Rejection: `429` `urn:birrapoint:rate-limited` + integer `Retry-After`.
  `PublicRead` (ADR-0053) covers `/public/**`: fixed window per client address (IPv6 by /64), config
  `RateLimiting:PublicRead` (default 120 per 60 s).
  `GrantRole` (FR-197) covers `POST /me/roles`: fixed window per JWT `sub`; config `RateLimiting:GrantRole`
  (default 10 per 60 s).
  `PaymentAccount` covers connecting and refreshing the payment account (each call waits for Stripe): fixed window per
  JWT `sub`; config `RateLimiting:PaymentAccount` (default 10 per 60 s). The Stripe webhook is not rate limited (ADR-0053).
- **Validation** (`BuildingBlocks.Validation.MediatR`, ADR-0037): `AddMediatRWithValidation` registers
  MediatR 12.5 and an internal `ValidationBehavior` that runs every FluentValidation validator before the
  handler. `MapValidation(o => { o.Type; o.Title; })` (both required) registers the `400` with camelCase
  field errors through the ProblemDetails block; BirraPoint passes `urn:birrapoint:validation`.
- **Entry rules**: email format is checked by one pattern, `EntryRules`
  (`src/Modules/BirraPoint.Organization/Domain/`), which also holds the entry and brewer limits of the registration
  form (FR-238).
- **Audit** (`BuildingBlocks.Audit`, ADR-0035): `IAuditWriter.Record(...)` stages an `AuditLog` row
  (`{before, after}` jsonb) in the caller's transaction; actor = Keycloak `sub` via
  `Composition/CurrentUserAuditActor` (host wiring between the Identity and Audit blocks); `RecordAs` names the actor for
  work without a session (the Stripe webhook records `stripe-webhook`, the payment expiry `payment-expiry`); registered with `AddAudit<AuditDbContext, CurrentUserAuditActor>()`.
  Entries are never deleted or reworded; `ReplaceActorAsync` (used only by an erasure) replaces the actor id.
- **Persistence** (ADR-0043): six data contexts on abstract `BirraPointDbContext` (`BirraPoint.Common/Persistence/`), each
  mapping one schema: `CatalogDbContext`, `OrganizationDbContext`, `JudgingDbContext`, `PublicationDbContext`
  (`src/Modules/BirraPoint.<M>/Persistence/`), `MessagingDbContext`, `AuditDbContext` (`BirraPoint.Common/Persistence/{Messaging,Audit}/`). One configuration per
  entity, central `CreatedAt`/`UpdatedAt` stamping, enums stored as strings (ADR-0004). Key constraints: unique
  `(JudgeId, BeerEntryId)` on `Evaluation`; `Evaluation.Total` is a stored computed column; unique
  `BeerEntryId` on `TableSample`; unique `(TastingTableId, SequenceOrder)`; partial unique index on
  open `DiscrepancyAlert`s; date-window check constraints on `Competition`. The BJCP 2021 catalog
  (125 styles, full guide text) is seeded by migration from the embedded
  `src/Modules/BirraPoint.Catalog/Persistence/Data/bjcp-2021.json`, with its SHA-256 pinned by a unit test (ADR-0005).
  **Schemas (ADR-0041)**: one per module by entity namespace (`catalog`, `organization`, `judging`,
  `publication`), plus `audit` set by the host for the building blocks; each context has its own `<schema>.__EFMigrationsHistory`; `public` empty. Map: `specs/001-birrapoint-mvp/data-model.md`.
  Each context has its own `InitialCreate` and snapshot under its `Migrations/` folder (Catalog's includes the seed);
  startup migrates Audit, Messaging, Catalog, Organization, Judging, Publication (`Host/Common/Persistence/StartupMigrations.cs`). `LegacyDatabaseGuard` stops
  startup, naming the reset command, on a database with `public` or `migrations.__EFMigrationsHistory`. Migration
  `RemoveJudgeProvisioning` (Organization) also stops, with the same hint, on a database with a judge without an account (ADR-0055), and
  `RemoveBeerImport` on one with a participant without an account (ADR-0056). Local reset: Aspire
  `db` -> Reset database (drops only `birrapoint`; Keycloak untouched). No cross-schema FKs: other modules' ids are plain
  columns validated through `Contracts/`. All contexts in a scope share one `NpgsqlConnection` and transaction
  (`SharedTransactionInterceptor`, `UnitOfWorkSaveChangesInterceptor`), so one `SaveChangesAsync` commits the module row,
  audit entry and outbox row together.
- **Integration events**: run on one MassTransit bus with the shared EF outbox/inbox in schema `messaging` (ADR-0045). The transport is chosen per deployment (ADR-0059; see the next bullet). Consumers are `IConsumer<T>` in each module's `Integration/`. The custom `BuildingBlocks.Messaging` block (ADR-0042) is removed; guarded `DropLegacyOutbox` migrations dropped the old per-module `OutboxMessages`/`InboxMessages` tables (they fail while a row is `Pending` or `Delivering`; startup checks every old outbox first and migrates nothing until all are drained). 
- **Transport** (`BirraPoint.Common/Messaging/`, ADR-0059): `Messaging:Transport:Type` = `Postgres` (default; SQL transport, schema `transport`) or `RabbitMq` (`ConnectionStrings:rabbitmq`; only `amqps` in production, every certificate error enforced). The local stack and, by default, the cloud use RabbitMQ; most integration tests use PostgreSQL. On RabbitMQ: one durable fanout exchange per message type, one queue per consumer, delayed messages in `<entity>_delay_short`/`_delay_long`, `BrokerRecovery` redeclares those and wakes the outbox, and an unreachable broker leaves the app serving and saving (`/health` `200` `Degraded`). With the startup migrations, `TransportDrainGuard` refuses RabbitMQ while the PostgreSQL transport holds messages for a consumer, and `OutboxAddresses` re-addresses undelivered outbox rows to the current transport.
- **Domain events** (FR-130, FR-131): aggregates raise `IDomainEvent` (`BirraPoint.Common/Domain`, a MediatR notification) through `Entity.Raise`. `DomainEventsInterceptor` (first in the context interceptor chain) publishes them through MediatR before the save, looping over events raised by handlers (max 10 rounds), so handler writes and outbox publishes commit with the change. Handlers live in `<Area>/DomainEvents/` and are the only producers of integration events (`IOutboxPublisher`) and of realtime pushes caused by aggregate changes; pushes are queued with `IAfterCommit` and run after commit (dropped on rollback). Slices never inject `IEventPublisher` or `IOutboxPublisher` (`SliceSideEffectTests`). Handlers per module: `Docs/modules.md`. `IOutboxPublisher` can delay a message, declared by its module with `AddDelayedMessage<T>()`. On PostgreSQL it arrives up to one transport poll late (cloud: 10 min by default, ADR-0025); on RabbitMQ it can be late behind a longer wait in the same delay queue.
  Contract: `specs/001-birrapoint-mvp/contracts/integration-events.md`.
- **Legacy job queue removed (ADR-0047)**: `BuildingBlocks.Jobs`, `JobsDbContext`, `DispatchJobs`, `JobWorker` and the forwarders are gone. Migration `DropLegacyJobs` (`MessagingDbContext`) refuses while `jobs."DispatchJobs"` has `Pending`/`Running` rows, otherwise runs `DROP SCHEMA jobs CASCADE` (`Down` is a no-op). `LegacyJobsDrainGuard` (`Host/Common/Persistence/`) stops startup before any context migrates when such rows exist. Messaging migrates before Organization and Publication, so the previous release (results pipeline, whose backfill migrations read `jobs."DispatchJobs"`) must have run first; drain and order rules in `Docs/deployment/{azure,aws}.md`. The two Publication integration-event consumers keep pinned receive-queue names (`StageGeneratePdfsOnCompetitionFinalized`, `StageRefreshOnEvaluationCorrected`).
- **Background work on MassTransit (Organization, ADR-0047)**: module-internal messages (`organization.send-application-decision`, `send-entry-confirmation`, `expire-entry-payment`, `send-refund-notice`, `close-erased-account`) with consumers in `<Area>/Jobs/`. Domain-event handlers publish them through the shared outbox, so the message commits with the aggregate change. Retries use the bus retry policy (`Messaging:Retry:Attempts`); `BackgroundAttempt` (`Common/Messaging`) = `GetRetryAttempt()+1`, final at the configured attempts. Only Publication records failed attempts, through `IIsolatedWriter` (`Common/Persistence`: own scope, connection and transaction; it must not touch rows the caller's transaction modified).
- **Background work on MassTransit (Publication, ADR-0047)**: `GeneratePdfs`, `BundleZip`, `SendResultEmail`, `RefreshResults` and `RebuildResults` (`publication.*`, ids only) are internal messages with consumers in `Publication/Dispatch/Jobs/`. `StartPipelineOnCompetitionFinalized` (from `CompetitionFinalized`) creates the `ResultsPipeline` row (no-op if it exists) and publishes `generate-pdfs`; each consumer publishes the next step through `IOutboxPublisher` (inside a consumer it goes through the consumer outbox, so the step commits with its writes and inbox row): `generate-pdfs` -> `bundle-zip` -> one `send-result-email` per participant (a `ResultEmailDelivery` row each, unique per competition and participant) plus the pending refreshes. `RequestRefreshOnEvaluationCorrected` (from `EvaluationCorrected`) either adds the entry to `ResultsPipeline.PendingRefreshEntryIds` while the archive is not built (under a row lock) or publishes `refresh-results`, which never emails. Status is Publication-owned: `DispatchStepRecorder` writes `Running` and failed attempts through `IIsolatedWriter`; `DispatchProgressNotifier` pushes `DispatchProgress` (`{ jobType, status, detail }`) to organizers after commit. `POST .../dispatch/retries` calls `ResultEmailDelivery.Retry()` (only from `Failed`), whose domain event handler publishes a new `send-result-email`; `GET .../dispatch` and `GET .../results/archive` read the new tables. Backfill migration `ResultsPipelineAndDeliveries` copies old job history (guarded by `to_regclass`).
- **Keycloak Admin** (`BuildingBlocks.Keycloak.Admin`, ADR-0037; registered with `AddKeycloakAdmin`
  from `Common/Keycloak/BirraPointKeycloak.cs`, which supplies the dev placeholder): client-credentials as
  `birrapoint-api-admin`. Operations: `GrantRealmRoleAsync` (`Accounts/GrantRole`), and `RemoveRealmRolesAsync` and
  `DeleteUserAsync` for erasures (`Accounts/Jobs`). The API creates no accounts and sets no passwords (ADR-0055).
  `KeycloakAdminOptions` validation (`ValidateOnStart`) rejects a missing `Authority`/`AdminClientId` and a missing,
  blank or host-placeholder `AdminClientSecret` outside Development/Testing.
- **Email** (`BuildingBlocks.EmailSender`, ADR-0035): MailKit `IEmailSender` (`SendAsync`,
  `SendWithAttachmentsAsync`), registered with `AddEmailSender(Smtp section)`; `SmtpOptions`
  (`Host`, `Port`, `UseStartTls`, `From`, `Username`/`Password`) validated on every send, optional SMTP
  auth/STARTTLS. BirraPoint supplies `BirraPoint <no-reply@birrapoint.local>` as the default `From`.
- **Payments** (`BuildingBlocks.Payments`, ADR-0052; `Stripe.net`): registered with
  `AddPayments(configuration, isProduction)`; Organization is the only caller (below). `IPaymentGateway` creates
  connected accounts (Accounts v2) and onboarding links, reads whether an account
  can charge (links, status and notifications use v1), creates (direct charge, idempotency key, cards only), expires and reads the state of hosted payment pages, and verifies a
  webhook over the raw bytes (5-minute tolerance, any API version) before reading it. Failures are a
  `PaymentException`: `Rejected`, `ProviderUnavailable` (10 s per attempt, SDK retries),
  `AlreadyInProgress` (Stripe `409`: the same request is still being answered),
  `NotConfigured`, `InvalidNotification`.

  | Mode | When |
  |---|---|
  | Disabled (calls fail with `NotConfigured`) | no keys (default) |
  | Stripe | `Stripe:SecretKey` and `Stripe:WebhookSecret` |
  | Simulated (also `IPaymentSimulator`) | `Payments:Provider=Simulated` (locally through the AppHost; `e2e:stack` sets it) |

  With the simulator only, `POST /api/v1/simulated-payments/{checkoutId}/{paid|expired}`
  (`Host/Extensions/SimulatedPaymentsExtensions.cs`) returns the signed notification Stripe would send; it changes nothing
  until the caller posts it to the webhook.

  The host logs `Payments mode: <mode>` at start. It does not start with an unknown provider, with the
  simulated one in `Production`, or, in Stripe mode, with only one of the two keys, a secret key other than
  `sk_live_`/`rk_live_` in `Production` (`sk_test_`/`rk_test_` elsewhere) or a webhook secret without `whsec_`.
- **Organizer's Stripe account** (Organization, US65–US67, ADR-0052): one connected account per organizer (Spain, full
  Dashboard, Stripe collects fees and covers losses), stored on `Organizers` with its last known status; its id never
  reaches the browser. `PaymentAccounts/Connect` locks the organizer row, creates the account only if there is none
  (idempotency key from the organizer id) and then a single-use link that returns to
  `Frontend:BaseUrl` + `/organizer/payments`. Every status change (`Refresh` and the webhook, through
  `StripeStatusUpdater`) locks the row before reading Stripe, so the order of notifications does not matter.
  `PaymentNotifications/Receive` is anonymous: it verifies the signature over the raw body (at most 256 KB, else `413`)
  and applies `account.updated` and the two payment-page events (below). A notification that changes something writes
  `StripeWebhookEvents` (unique event id) in the same transaction; one that changes nothing is not stored and answers
  `200`. A Stripe failure while reading an account stores nothing and answers `503 payments-unavailable`, so Stripe
  repeats it.
- **Paid entries** (Organization, US68–US74, ADR-0052):
  - `Competitions.PricePerBeerCents` (50 to 50000, `null` = free). Setting a price, or publishing with one, needs the
    stored account status "can charge". The price is fixed while any beer holds a place. `PUT /competitions/{id}` takes
    the competition row lock for this.
  - A beer **holds a place** if `Registered`, or `PendingPayment` before `ReservedUntil` (`PlaceHolding.At`). This counts
    for the entry limit, the brewer's 10, `Full`, categories in use and the price lock. Tables, conflicts, Best of
    Show, results and the organizer's list see only `Registered`. A place is free from `ReservedUntil` on, computed on
    read; the stored `Expired` is written later (below).
  - Registration has two steps. It creates the beers (`PendingPayment`, blind code included) and one `EntryPayment`
    under the competition lock and commits. Then, with no lock, `CheckoutOpener` asks Stripe for the page and stores it.
    If the page cannot be opened, the payment and its beers are deleted. A repeated `submissionId` reuses the payment.
  - The page takes payment for 31 minutes; the place is kept 35.
  - Cancelling closes the page in Stripe first, then withdraws every beer of the payment. While the account cannot
    charge, registration is paused (`409 payments-paused`).
  - **Only a notification confirms** (`checkout.session.completed`). The payment is found by its page id; account, amount
    and currency must match, and the page must be paid, else nothing changes and a warning is logged. Stripe is not
    called. The payment keeps `PaymentIntentId` and `ConfirmedAt`.
  - `EntryPayments/Shared/PaymentSettler` ends a payment and its beers in one transaction, locking the competition and
    then the payment. In time: the beers are `Registered`, the confirmation email is queued and Best of Show is
    recalculated. Late (past `ReservedUntil`): the same only if all beers still fit the entry limit and the brewer's 10
    and their categories and styles are still offered. Otherwise, and also when the competition is no longer `Active` or
    the brewer had cancelled, the payment is `RefundDue` (final): the organizer (with the Stripe `pi_` reference) and the
    brewer get one email each, and the money is returned by hand in Stripe (`Docs/deployment/<cloud>.md`).
  - **Expiry**: `checkout.session.expired`, or `organization.expire-entry-payment`, staged with each reservation and
    delivered at `ReservedUntil`. No periodic job (ADR-0025).
- **Realtime** (`Realtime/`): `CompetitionHub` at `/hubs/competition`, server → client only.
  `JoinCompetitionAsOrganizer` (role + ownership via `ICompetitionAccess.GetOwnedAsync`) and `JoinTable` (active `TableJudge`
  membership via Judging's `ITableMembership` and `IJudgeDirectory.FindJudgeIdsAsync`, by account), reading `Context.User`; no `DbSet` access. `IEventPublisher` emits after commit; enums serialize as
  strings (ADR-0007).

### Modules (ADR-0044)

Each module is a project, `src/Modules/BirraPoint.<M>/`, referencing only `BirraPoint.Common`, `BirraPoint.Contracts` and
building blocks, so the compiler rejects a cross-module use. Its only public type is `<M>Module : IModule`; the host lists
the four modules explicitly in `Program.cs`. Layout: `Domain/` (aggregates with private setters: `Competition`,
`Evaluation`, `TastingTable`, `DiscrepancyAlert`), `Errors/`, `Persistence/` (own context and `Migrations/`),
`Integration/` (contract implementations, integration-event handlers) and flat slices
`<Area>/<Slice>/{Endpoint,Request,Handler,Response}.cs` with `<Area>/Setup.cs`, `<Area>/Shared/` and `<Area>/Jobs/`.
Writes go through aggregates; reads project with `AsNoTracking()`. One data context and one PostgreSQL schema per module
(ADR-0041, ADR-0043); one shared database and connection. Per-module routes, tables, contracts, events and jobs:
[`modules.md`](modules.md). `tests/BirraPoint.Api.UnitTests/Architecture/` enforces graph, layout and read/write rules.

| Module | Features | Entities |
|---|---|---|
| **Catalog** | Catalog | `BjcpStyle` (global read-only reference data, no dependencies) |
| **Organization** | Accounts, Competitions, PublicCompetitions, Entries, EntryPayments, JudgeApplications, Judges, PaymentAccounts, PaymentNotifications | `Organizer`, `StripeWebhookEvent`, `Competition`, `CompetitionCategory`, `CompetitionCategoryStyle`, `Participant`, `BrewerProfile`, `BeerEntry`, `EntryPayment`, `EntryCollaborator`, `Judge`, `JudgeApplication`, `JudgeProfile` |
| **Judging** | Tables, TastingOrder, Evaluations, Monitoring | `TastingTable`, `TableJudge`, `TableSample`, `Evaluation`, `DiscrepancyAlert` |
| **Publication** | Dispatch | `GeneratedScoreSheet`, `ResultsArchive` |

Dependency direction: Catalog <- Organization <- Judging <- Publication (+ Publication -> Organization).
`src/BirraPoint.Contracts/<M>/` is the only surface another module may reference (interfaces, DTO records,
`IntegrationEvents/`; never EF entities). Implementations are `internal sealed` in `src/Modules/BirraPoint.<M>/Integration/`,
registered by `<M>Module.AddServices` (ADR-0034, ADR-0044).

| Contract | Defined in | Implemented by |
|---|---|---|
| `IStyleCatalog` | Catalog | Catalog |
| `IConflictOfInterestChecker` | Organization | Organization |
| `IJudgeDirectory` (the account's judge records, display names, `JudgeSummary` ordered by DB collation, competition membership and a row lock on judges being seated) | Organization | Organization |
| `ICompetitionAccess` (`GetOwnedAsync` ownership check, `GetAsync` snapshot, `GetStatesAsync` batch) + `CompetitionSnapshot(Id, Name, State)`, `CompetitionState` | Organization | Organization |
| `IEntryDirectory` (anonymous `EntrySampleInfo`, competition membership of `Registered` entries, `LockCompetitionEntriesAsync` for seating; BR-01/FR-019, property set pinned by a unit test) | Organization | Organization |
| `IResultRecipients` (`ResultEntry`, `ResultRecipient`; results delivery only) | Organization | Organization |
| `IStoredEvaluations` | Judging | Judging |
| `ICompetitionFinalizationGuard`, `IEntryTableAssignments`, `IJudgeSeats` (consumer-owned ports, avoid a cycle) | Organization | Judging |
| `IntegrationEvents/CompetitionFinalized` | Organization | published by Organization; handled by Publication |
| `IntegrationEvents/EvaluationCorrected` | Judging | published by Judging; handled by Publication |

Event flows (MassTransit outbox/inbox, ADR-0045; payloads and subscribers in `contracts/integration-events.md`):

- **Finalize**: `ChangeCompetitionStateCommand` publishes `CompetitionFinalized`; Publication creates the `ResultsPipeline` and publishes `generate-pdfs` (chain above).
- **BOS flags (FR-018, FR-226)**: An entry is flagged while an accepted judge owns or collaborated on it,
  seated or not. Organization's `BosFlagRecalculator` runs in the transaction of an accept, a reject, a beer
  registration, edit or confirmed payment, under the competition row lock.
- **Conflict of interest (FR-017, FR-248)**: a judge and a participant are compared by account; collaborators, who have
  none, by email. Best of Show uses the same rule. It is enforced when a table is created or updated (ADR-0056).
- **Beer registration (FR-240 to FR-244)**: all beers of a form or none, reserved in one transaction under the competition row
  lock (also taken by category changes). A repeated `submissionId` returns the stored entries.
  Every participant has an account and is found only by it (FR-335); the email stays unique per competition, so another
  account's address is refused (`409 email-not-verified`).
  `Participant.RecordRegistration` raises `BeerEntriesRegistered`, whose handler publishes `SendEntryConfirmation`
  through the outbox. Free beers raise it at registration, paid ones when their payment is confirmed.
- **A brewer's beers (FR-262 to FR-275)**: `GET /me/entries` and `/me/entries/{id}`, `PUT` to edit, `POST …/withdraw`,
  own account only (`404` otherwise). A beer is locked (`409 entry-locked`, `reason`) when it is `withdrawn` or `expired`, the
  registration window is not open or the competition is not `Active` (`registration-closed`; full counts as open), or it
  is at a table (`at-table`). A beer waiting for payment can be edited but not withdrawn (`payment-pending`): the
  payment is cancelled instead. `BeerEntry.Version`, grown by the brewer's edits, refuses stale changes
  (`409 concurrent-edit`). Each edit and withdrawal is audited with field names only. A withdrawn beer counts for no
  limit and is left out of tables, conflict of interest, Best of Show, results, recipients and
  public counts. The organizer's list and file still show it.
- **Lock order** for beers (FR-273): competition row, then judges' rows, then beers' rows by id. Edit and withdraw take
  the competition and the beer (`FOR UPDATE`); creating or updating a table takes the judges and then the beers
  (`IEntryDirectory.LockCompetitionEntriesAsync`, `FOR SHARE`), so a beer is never both withdrawn and seated.
- **Judge allergies (FR-251 to FR-261)**: health data. `AllergyDeclaration` is a value object (closed list of the 14
  EU allergens, other text, consent moment and version; `null` when nothing is declared) held by `JudgeProfile`,
  `JudgeApplication` and `Judge`. Only the judge and the competition's organizer receive it (the organizer not
  for withdrawn or rejected applications); it is in no contract
  between modules, hub event, email or audit entry. The judge corrects it until `InEvaluation`
  (`PUT /me/judge-applications/{id}/allergies`, under the competition row lock). EF `FromSql` cannot materialize these
  three entities (column names of the complex property): lock with a `SELECT 1 … FOR UPDATE` command, then query.
- **Erasing personal data (FR-346 to FR-363, ADR-0058)**: `Accounts/PreviewErasure` and `Accounts/EraseData`; one
  transaction (`Accounts/Shared/PersonEraser`), competition locks then profile locks (`Persistence/ProfileLocks`).
  Refused (`409 erasure-blocked`) while an accepted judge or a brewer with registered beers is in a competition in
  evaluation, or finished with results in progress. Before the evaluation the person leaves (`ISeatRelease`);
  afterwards the rows stay anonymous ("Juez anónimo", "Participante eliminado", no email shown or written to), and
  sheets naming the judge are rebuilt without email (`IStoredResults`). `close-erased-account` deletes the Keycloak
  account (an organizer's only loses `JUDGE`/`BREWER`), retrying every 5 min; the id is forgotten one hour later and
  until then refused (`409 account-erased`) on applying, registering beers and taking a role.
  Personal data of judges and brewers is held in:

  | Where | What |
  |---|---|
  | `organization`: `BrewerProfiles`, `JudgeProfiles` | profile, allergies (deleted) |
  | `organization`: `Participants`, `Judges`, `JudgeApplications` | identity, contact, BJCP data, preferences, allergies (anonymised) |
  | `organization`: `BeerEntries`, `EntryCollaborators`, `EntryPayments.CheckoutUrl` | beer texts and dates, collaborator emails, payment page (deleted) |
  | `organization.AccountErasures` | account id, temporarily |
  | `publication`: `GeneratedScoreSheets`, `ResultsArchives` | judge names (rebuilt) |
  | `publication.ResultEmailDeliveries` | error text of a send (deleted) |
  | `audit` log | actor id (replaced) |
  | Keycloak; the judge's device (Dexie drafts and outbox) | account (deleted); unsent evaluations (cleared on the device used) |

  Kept on purpose: judges' free-text comments, payment amounts and references, and an organizer's own account data.
  **A new table or column with personal data must be added to `PersonEraser`** (Publication data through
  `IStoredResults`). The integration test `NothingOfThePersonIsLeftInAnyTable` searches every table, but only for the
  values it enters, so add them there too.
- **Table progress (FR-383)**: one rule, `Judging/Evaluations/Shared/TableProgressCount`: only active judges count, in
  what is expected and in what is done. A removed judge's evaluations stay valid and readable. Used by `GetProgress` and
  `GetTableProgress` (both through `Monitoring/Shared/TableProgressReader`), `Tables/Shared/TableProjector` and
  `EvaluationCompletedHandler`.
- **Judge decision (FR-222)**: `JudgeApplication.Decide` raises `JudgeApplicationDecided`, whose handler publishes
  `SendApplicationDecision` through the outbox; the consumer emails only while the decision is the current one.
- **Correction after `Finalized` (FR-083)**: `CorrectEvaluationCommand` publishes `EvaluationCorrected`; Publication
  stages `RefreshResults` (regenerates that entry's PDF if a sheet exists, rebuilds the ZIP if an archive exists, no
  emails; ZIP built by `Dispatch/Shared/ResultsArchiveBuilder`).

Boundary rule: project references (a module never references another module) plus the architecture tests in
`tests/BirraPoint.Api.UnitTests/Architecture/`; `DbContextModelTests` asserts each context maps only its own schema.

### Domain

Entities: `Organizer`, `Competition`, `CompetitionCategory`, `CompetitionCategoryStyle`,
`BjcpStyle`, `Participant`, `BrewerProfile`, `BeerEntry`, `EntryCollaborator`, `Judge`, `JudgeApplication`, `JudgeProfile`,
`TastingTable`, `TableJudge`, `TableSample`, `Evaluation`, `DiscrepancyAlert`,
`EntryPayment`, `GeneratedScoreSheet`, `ResultsArchive`, `StripeWebhookEvent`, `AccountErasure`, `AuditLog`. Full schema: `data-model.md`.

**Publishing** (FR-182–FR-185): `Competition.Publish` is the only way from `Draft` to `Active`. It needs both
registration dates and a category with a style (`409 publication-incomplete` lists all that is missing) and sets
a permanent, unique `Slug` (`CompetitionSlug`: from the name, `-2`, `-3`… when taken, `concurso` if nothing is
left). With a price, the account must also be able to charge (`409 payment-account-required`). `ChangeState` takes a transaction advisory lock while publishing, so equal names cannot pick the same
slug. While `Active`, the dates cannot be cleared. The `CompetitionSlug` migration backfills
`concurso-<end of id>` on competitions already past `Draft`. The registration state (`Open`, `Upcoming`, `Full`,
`Closed`) is computed on read by `RegistrationWindow` in `Europe/Madrid`, never stored.

### Feature slices (`src/Modules/BirraPoint.<M>/<Area>/<Slice>/`) — all under `/api/v1`

Layout (ADR-0044): each slice folder holds `Endpoint.cs`, `Request.cs` (command or query + validator), `Handler.cs` and
optionally `Response.cs`; the area's `Setup.cs` declares the route groups and policies, `Shared/` holds types shared by its
slices. Namespaces equal folders (IDE0130). Integration tests mirror the routes. Full route list: [`modules.md`](modules.md).

| Slice | Endpoints (role) | Notes |
|---|---|---|
| **Catalog** | `GET /styles`, `GET /styles/{code}` (any authenticated) | list sorted by numeric category; detail = vital stats + guide text (FR-049) |
| **Accounts** | `POST /me/roles` (any authenticated) | grants `ORGANIZER`, `JUDGE` or `BREWER` to the caller's own account, never removes one; nothing is stored in the database; other values `400`; a Keycloak failure is the generic `500` and safe to retry |
| **Accounts** (erasure) | `GET`/`POST /me/erasure` (JUDGE, BREWER) | own account only; the `GET` says what would happen; the `POST` needs `{ confirmation: "BORRAR" }` and answers `204`. Errors `erasure-blocked`, `account-erased`, `payments-unavailable` |
| **Competitions** | `GET/POST /competitions`, `GET/PUT /competitions/{id}`, `POST /competitions/{id}/state`, `GET/PUT /competitions/{id}/categories`, `GET /competitions/{id}/entries` (`Competitions/ListEntries`, registered beers only, feeds the table board and the monitor) (ORGANIZER) | new competitions are `Draft`; `Active` publishes (see Domain); `List`/`Get` return `slug`; edits only in `Draft`/`Active`; `CompetitionStateMachine` enforces FR-006 under a `FOR UPDATE` row lock (concurrent transitions: one wins, rest `409`); `Finalized` requires every table `Closed` (`409 tables-still-open`) and publishes `CompetitionFinalized` in the same transaction; emits `CompetitionStateChanged`. Categories (FR-052) are organizer-defined groups of BJCP styles, full-replace `PUT`, a style in at most one category. Create and update carry `pricePerBeerCents`, audited on change (`409 payment-account-required`, `price-locked`). A category that keeps its name keeps its id; losing a category or style that has beers is `409 category-in-use` (FR-250) |
| **PublicCompetitions** | `GET /public/competitions`, `GET /public/competitions/{slug}` (anonymous) | published competitions only (`Active` and later); a draft and an unknown slug give the same `404`. The detail shows the price per beer. No ids, person or entry data, or entry counts; `logoUrl` only if `https`. Style names from `IStyleCatalog`. Rate limited (`PublicRead`) |
| **Entries** | `GET /competitions/by-slug/{slug}/entry-form`, `POST …/by-slug/{slug}/entries` (BREWER) | 1 to 10 beers per form and per brewer and competition; consent version stored; each beer gets a blind code the brewer never sees, and is `Registered` (free) or `PendingPayment` (with a price, answering the payment page); `BrewerProfile` pre-fills the next form and is copied to `Participant`. Errors `registration-closed`, `entry-limit-reached`, `email-not-verified`, `price-changed`, `payments-paused`, `payments-unavailable` |
| **Entries** (own beers) | `GET /me/entries`, `GET`/`PUT /me/entries/{id}`, `POST /me/entries/{id}/withdraw` (BREWER) | grouped by competition, never a blind code, table or Best of Show mark; edits follow the registration rules and recalculate Best of Show; a withdrawal is final and keeps the row (`Status = Withdrawn`); beers waiting for payment or expired are listed too; `payment` (with its status) comes while it is `Pending`, `Paid` or `RefundDue`. Errors `entry-locked`, `concurrent-edit` |
| **Entries** (organizer) | `GET /competitions/{id}/registrations`, `GET …/registrations/export` (ORGANIZER) | read-only, own competitions only (`404` otherwise), in any competition state. Every entry whatever its status, with brewer and payment status (`Free`, `Pending`, `Paid`, `Expired`, `Cancelled`, `RefundDue`), both as of the moment of the request. List and file come from one query (`Entries/Shared/CompetitionRegistrations`). The export is an `.xlsx` with every entry, made on request and not stored (`RegistrationsWorkbook`, ClosedXML, ADR-0057). Kept apart from `GET …/entries` so that only registered beers can reach a table |
| **EntryPayments** | `GET /me/payments/{id}`, `POST …/checkout`, `POST …/cancel` (BREWER) | own payments only (`404` otherwise); no Stripe id or blind code. Status `Pending`, `Paid`, `Expired`, `Cancelled` or `RefundDue`. `GET` only reads. `checkout` returns the page already open. `cancel` withdraws every beer of the payment. Errors `payment-expired`, `payment-not-pending`, `payments-unavailable` |
| **JudgeApplications** | `GET /competitions/by-slug/{slug}/judge-application`, `POST …/judge-applications`, `GET /me/judge-applications`, `POST /me/judge-applications/{id}/withdraw`, `PUT /me/judge-applications/{id}/allergies` (JUDGE); `GET /competitions/{id}/judge-applications`, `POST …/{applicationId}/decision` (ORGANIZER) | one application per account and competition, applying while registration is `Open` or `Full`; data, allergies included, copied from the form to `JudgeProfile` and the application. A `Judge` row means accepted (ADR-0054), and accepting is the only way to create one (ADR-0055): accepting creates or updates the one of that account, rejecting deletes it unless seated (`409 judge-seated`, `IJudgeSeats`). Decisions frozen from `InEvaluation`, audited and emailed. Judge data is visible only to its owner and the competition's organizer (FR-227) |
| **Judges** | `GET /competitions/{id}/judges` (ORGANIZER) | the competition's judges with their declared allergies, for the table board |
| **PaymentAccounts** | `GET /me/organizer/stripe`, `POST …/onboarding`, `POST …/refresh` (ORGANIZER) | own account only; `GET` returns the stored status and never calls Stripe; `refresh` answers `refreshed: false` when Stripe does not. `503 payments-unavailable` (`retryable`) |
| **PaymentNotifications** | `POST /webhooks/stripe` (anonymous, signed) | `account.updated`, `checkout.session.completed`, `checkout.session.expired`. `400 invalid-webhook-signature` without effects; `200` for repeated events, other types, unknown accounts or pages and mismatches |
| **Tables** | `/competitions/{id}/tables`: list, create, `PUT {tableId}` (full desired state; also the only live judge-removal surface, ADR-0030)  (ORGANIZER) | `TableAssignmentApplier` validates conflict of interest over the whole submitted set before any write (`409 conflict-of-interest`, FR-017) and returns the entries the added judges own, to warn the organizer. It locks the judges' rows before saving, so a rejected judge is never seated (ADR-0054), and then the beers' rows, so a withdrawn beer is never seated. Stats per table: mean real ABV, style count/list. Slices `Tables/Create`, `Tables/List`, `Tables/Update`; shared `TableAssignmentApplier`, `LiveEditRules`, `LiveJudgeRemoval` in `Tables/Shared/`. In `InEvaluation`, `UpdateTable` accepts only a pure judge removal (`LiveEditRules`: name and samples unchanged, judges a subset of active ones; anything else `409 invalid-state-transition`); `LiveJudgeRemoval` soft-removes under a table row lock, keeps submitted evaluations, re-reconciles open discrepancies, audits `JudgeRemoved`, emits `JudgeRemoved` + `DiscrepancyResolved` after commit |
| **TastingOrder** | `/me/tables`: list, `{tableId}/samples`, `{tableId}/judges`, `POST {tableId}/order` (JUDGE) | blind DTOs (`TastingOrder/Shared/Dtos/JudgeSampleDto.cs` + slice `Response` types): blind code, style, ABV, entry instructions — never beer name or participant fields (FR-019, exception for `EntryInstructions`, ADR-0056). Fix order is one-shot under `SELECT … FOR UPDATE`; emits `TableOrderFixed` to judges and organizers |
| **Evaluations** | `POST /me/tables/{tableId}/evaluations`, `PUT …/evaluations/{id}` (adjust), `GET /me/tables/{tableId}/discrepancies`, `POST /me/tables/{tableId}/close`, `GET /me/tables/{tableId}/close-readiness` (JUDGE); `PUT /competitions/{id}/evaluations/{id}` (ORGANIZER correction) | submit: replay check first (idempotent `200`), then gates (state `InEvaluation`, order fixed, table open, strict sequence), insert, unique-violation catch → replay (race-safe, R-07). Discrepancy: a judge is involved if their total differs by > 7 from another judge's on the same sample; `PendingConsensus` + one `DiscrepancyAlert`; only involved judges can adjust. Close: row lock, requires every active judge × sample and no open alert; emits `TableClosed` (`{tableId}` to judges, + consolidated means to organizers). Correction: any table state, same caps, audited (FR-035). Optional structured descriptors + feedback stored as jsonb (ADR-0015) |
| **Monitoring** | `GET /competitions/{id}/progress`, `GET …/tables/{tableId}/progress`, `GET …/tables/{tableId}/judges/{judgeId}/evaluations`, `GET …/entries/{entryId}/evaluations` (ORGANIZER) | read-only, own competitions only (`404` otherwise). Progress: per table and, in `samples`, per beer (blind code and style, open-discrepancy flag; no beer name or entrant). Table read: judges (removed ones marked), beers, submitted evaluations (a missing judge and beer pair is pending) and open discrepancies. Judge read: that judge's sheet for each beer of the table. The progress reads run a fixed number of queries. Entry drill-down: full evaluations with judge names, consolidated mean once the table is closed |
| **Dispatch** | `GET /competitions/{id}/results/archive` (`200` ZIP / `202` status), `GET …/dispatch`, `POST …/dispatch/retries` (ORGANIZER) | `GeneratePdfs` (QuestPDF, one sheet per entry, no entrant identity) → `BundleZip` (`{Competition}/{ParticipantId}/{Style}_{BlindCode}.pdf`) → `SendResultEmail` per participant. Bytes stored as `bytea` (ADR-0010). Competition-wide, including entries never assigned to a table. Retry re-publishes the failed step |

### SignalR events

`CompetitionStateChanged`, `EvaluationCompleted`, `TableOrderFixed`, `TableProgressChanged`, `TableClosed`,
`DiscrepancyRaised`, `DiscrepancyResolved`, `JudgeRemoved`, `DispatchProgress` — payloads per
audience in `contracts/signalr-hub.md`.

## Frontend (`src/Birrapoint.Web/`, Angular 20)

Standalone components + Signals, zone-based change detection (ADR-0003), PWA (`ngsw`, production
only), Tailwind CSS v4, Angular-lockstep packages pinned to 20.x (ADR-0002). UI text is Spain
Spanish and the page declares `lang="es"`; the BJCP guide and the technical detail of a failed
email are marked `lang="en"`.
Initial bundle ≈ 251 kB gzip (budget 500 kB).

### Core (`core/`)

- **`api/error-messages.ts`** (FR-373 to FR-378): the only place that turns an API error into a
  message, chosen by its type (`errorMessage`, `fieldMessages` for rejected fields); the API texts
  are never shown. `app/error-texts.spec.ts` fails when the types differ from the `rest-api.md`
  catalog or a screen shows the text of the API.
- **`config/`** (ADR-0017): `main.ts` loads and validates `/config.json` before bootstrap and
  provides `APP_CONFIG`. Cached by the service worker (`freshness`) so an installed PWA boots
  offline.
- **`auth/`**: `keycloak-angular` with `check-sso` + PKCE S256 and auto token refresh (ADR-0012).
  A full load of `/concursos` or `/concursos/:slug` skips `check-sso` and the login iframe, so anonymous pages need
  no round trip to
  Keycloak (their brand link is a plain `href`, which reloads and checks again). The bearer interceptor only
  matches `${apiBaseUrl}/api`. Guards: `organizerGuard`,
  `judgeGuard`, `brewerGuard`, `judgeRegistrationGuard`, `brewerRegistrationGuard` (role held, whichever is
  active), `homeRedirectGuard`, `roleSelectGuard`, `settingsGuard`. Accounts with several roles pick
  one of those they hold at `/select-role`; `ActiveRoleService` keeps the choice per tab (signal, mirrored to
  `sessionStorage`) — UX only, the backend still enforces real roles. Logout clears it.
- **Sign-up path** (`core/auth/signup-path.service.ts`, ADR-0049): a button records the path in `sessionStorage` and
  leaves for Keycloak (organizer: `register()`; judge and brewer: `login()`, also when already signed in), returning to
  `/auth/return?intent=…&competition=<slug>`. That page grants at once if this tab started the path, otherwise asks for
  one confirmation; then `POST /me/roles`, forced token refresh, the granted role becomes the active one, and it goes
  to the destination. The recorded path is removed only after a successful grant.
- **`layout/bp-page-shell`** (ADR-0014): topbar + `<main>` shell used by every screen, with the
  fixed "Cambiar rol" (several roles only), "Ajustes" and "Cerrar sesión" actions.
- **`api/`**: `ApiClient` (`get/post/put/delete/getBlob` → `ApiError` from ProblemDetails; the closed
  URN list in `problem-details.model.ts`) and the shared API services (competitions, public competitions, catalog,
  entries, brewer entries, entry payments, tables, monitoring, dispatch, judge applications, payment account).
- **`navigation/`**: `ExternalNavigation`, the testable way to leave the app (Stripe's pages).
- **`realtime/`**: `CompetitionHubService` — token via `accessTokenFactory`, automatic
  reconnect, re-joins tracked groups on reconnect, typed `on<K>()` streams; `start()` returns the
  pending start when there is one. Features re-fetch state after reconnect. `live-competition.ts` is the shared live
  following of the organizer monitoring screens: it joins the competition (optionally filtered to one table), listens to
  `EvaluationCompleted`, `TableOrderFixed`, `DiscrepancyRaised`/`Resolved`, `TableClosed` and `JudgeRemoved`, asks for
  a refresh on them and each time it joins or reconnects (throttled to 250 ms), starts the connection again every 5 s
  when it cannot start or is lost for good, and leaves on destroy.
- **`offline/`** (R-08): Dexie `drafts` (key `beerEntryId`, index `tastingTableId`) and `outbox`
  (key `idempotencyKey`, index `tastingTableId`). `SyncService.saveDraft` debounces ≤ 300 ms.
  `submit()` writes the outbox first, then tries one send (15 s timeout): `200/201` clears it,
  `400/409` is shown to the judge, `404` means the judge was removed (purge + eject), anything else
  stays queued. `replayOutbox()` runs on `online`, service start and after each submit, with
  capped backoff. No Background Sync API.

### Routes and features (`features/`)

| Route | Component (feature) | Purpose |
|---|---|---|
| `/` · `/auth/handoff` | `features/auth/welcome`, `keycloak-handoff` | public landing (callers with a role are redirected to their workspace); sign in or create an organizer account, Keycloak-hosted. A signed-in account without a role sees a variant: become organizer, browse competitions, sign out |
| `/auth/return` | `features/auth/auth-return` (lazy, no guard) | end of every sign-up path: activating, confirm, retry, invalid link, not signed in |
| `/concursos` · `/concursos/:slug` | `features/public-competitions` (lazy, no guard) | anonymous listing and detail, mobile first, linked from the welcome page. The judge and beer registration buttons start the sign-up path |
| `/concursos/:slug/juez` | `features/registration` (lazy) | judge application form, pre-filled from the profile, or the application's status with withdraw (`JUDGE`, otherwise redirect to `/concursos/:slug`). The form asks the optional allergy question (`shared/judges/allergies-field`) |
| `/concursos/:slug/cervezas` | `features/registration/beer-registration` (lazy) | brewer details pre-filled from the profile, 1 to 10 beers, privacy consent, confirmation; one submission id per attempt, typed data kept after a refusal; with a price it shows the total and goes to Stripe, and says when payments are paused (`BREWER`, same redirect). The beer fields are `shared/entries/beer-form` |
| `/judge/applications` | `features/judge-applications` (lazy) | "Mis solicitudes", linked from "Mis mesas"; declared allergies, correctable until the evaluation starts (`JUDGE`) |
| `/brewer/entries` | `features/brewer` (lazy) | "Mis cervezas": beers by competition with status and lock reason, continue or cancel a pending payment, a notice for a charge to be returned, withdraw with confirmation (says a paid beer is not refunded automatically), link to the registration form to add more (`BREWER`) |
| `/brewer/entries/:id` | `features/brewer` (lazy) | edit with `shared/entries/beer-form`, or read-only data with the reason; a stale save offers to load the current data (`BREWER`) |
| `/brewer/payments/:id` | `features/brewer` (lazy) | return page from Stripe: pending, paid, expired, cancelled or to be returned, with beers and total; continue or cancel; polls every 3 s for 2 minutes, then offers a button (`BREWER`) |
| `/select-role` | `features/auth/role-select` | picker among the roles held |
| `/settings` | `features/settings` | profile from `keycloak-js`; for `JUDGE`/`BREWER`, "Borrar mis datos": preview, warnings, typed word, then clears drafts, outbox and the chosen role and signs out |
| `/cuenta-borrada` | `features/settings` (lazy, no guard) | end of an erasure; contacts Keycloak for nothing |
| `/organizer/dashboard` | `features/dashboard` | own competitions with state badge, advance-state action with confirm (FR-051; the first one is "Publicar" and names what is missing), public link with copy button, link to "Cobros"; routes `Draft`/`Active` to the wizard, `InEvaluation`/`Finalized` to the monitor |
| `/organizer/payments` | `features/organizer-payments` (lazy) | "Cobros": the four account states (not connected, incomplete, under review, ready), connect or continue in Stripe; `?stripe=return` refreshes from Stripe, `?stripe=expired` shows a notice (`ORGANIZER`) |
| `/organizer/competitions/new` · `/:id` | `features/competition-wizard` | 6 steps: basics → details → categories/styles → beers (public link with copy button while `Active`; read-only list of every entry with blind code, brewer, status and payment, filtered in the browser, and the `.xlsx` download of all of them) → judges (same shared link component, applications review with accept/reject) → table board. `?step=N` in the URL; unsaved-changes guard between steps; read-only ("Modo consulta") in `InEvaluation`/`Finalized` |
| `/organizer/competitions/:id/tables` | `features/table-management` | standalone table board (same `TableBoardComponent` as wizard step 6): drag & drop with keyboard "Mover a" fallback, click-vs-drag directive, pool filters/sort, COI dialog, BOS banner; judges who declared allergies are marked, with the detail in the judge panel. The applications review (wizard step 5) lists them too |
| `/organizer/competitions/:id/monitor` | `features/dashboard` (monitor) | live progress per table and beer, from `GET …/progress` (it does not ask for `GET …/entries`, which has beer names); link to each table; judge removal (lists active judges only); read-only detail of a beer, fetched when selected and again on each live event; links to wizard and dispatch |
| `/organizer/competitions/:id/monitor/tables/:tableId` | `features/dashboard` (`table-progress`, lazy) | live state of each evaluation by judge and by beer, open discrepancies with totals, removed judges marked; link to each judge |
| `…/monitor/tables/:tableId/judges/:judgeId` | `features/dashboard` (`judge-evaluations`, lazy) | live, read-only sheet of one judge for each beer of the table |
| `/organizer/competitions/:id/dispatch` | `features/results-dispatch` | per-participant email status, retry, ZIP download (blob via `HttpClient`) |
| `/judge/tables` | `features/judge-tables` | assigned tables; ejection banner |
| `/judge/tables/:tableId` | `features/judge-tables` | blind sample list, reorder (drag + move up/down), fix order, sequential "Evaluar", close table (marked unavailable, and explains why, until the server says it can close, FR-178), discrepancy banner |
| `/judge/tables/:tableId/samples/:beerEntryId` | `features/evaluation-sheet` | five capped sections with free navigation, each scored on a bar that starts as not scored and blocks sending until used (FR-364, FR-366), structured descriptors (sliders, closed lists, off-flavors, "inappropriate" flags), feedback, summary + submit; offline badge; collapsible BJCP style reference |
| `/judge/tables/:tableId/discrepancies` | `features/discrepancy` | open alerts with totals comparison and adjustment form with the same score bars (online-only) |

Shared primitives live in `shared/components/` (`bp-button`, `bp-input`, `bp-alert`, `bp-topbar`,
`bp-textarea`, `bp-checkbox`, `bp-step-actions`, `bp-public-page`, `bp-confirm-dialog`, `bp-score-slider`, `bp-badge`). Design tokens and guidance: `Docs/design/`.
`shared/evaluations/` holds the descriptor catalog, its Spanish texts and the read-only `app-evaluation-record`
(detail of a beer on the monitor and the judge page).

## Testing and quality gates

| Suite | Command | Scope |
|---|---|---|
| Backend unit | `dotnet test tests/BirraPoint.Api.UnitTests` | pure rules, validators, handlers, auth, consumers |
| Backend integration | `dotnet test tests/BirraPoint.Api.IntegrationTests` | `WebApplicationFactory` + one Testcontainers PostgreSQL per run (`TestHost/SharedPostgres`), each test class on its own database cloned from a migrated template; `TestJwtIssuer` signs test tokens with real `realm_access` claims; contract tests assert blind DTO field absence |
| Frontend unit | `cd src/Birrapoint.Web && npx jest` | jest-preset-angular, jsdom, `fake-indexeddb`; hand-rolled fakes, no mocking library; `design-system.spec.ts` rejects fixed colours and unstyled buttons (FR-372) |
| E2E + a11y (full) | `cd src/Birrapoint.Web && npm run e2e:stack -- <playwright args>` | Playwright (Chromium) per story + `e2e/a11y/routes.a11y.spec.ts` axe sweep (organizer, judge and `/select-role` routes). `scripts/e2e-stack.mjs` starts the AppHost only if nothing answers on :4200, waits for PWA, API, Keycloak and Mailpit, runs Playwright and stops only what it started; an AppHost it starts uses the simulated payment provider (log: `e2e-logs/apphost.log`; resource detail in `~/.aspire/logs`). Cold stack start 61-154 s; full run with `--workers=2` 726-852 s wall. Config uses `workers: 2` locally |
| E2E smoke | `npm run e2e:smoke` (excludes `@quarantine`; runs in CI on PR, `main` and release; the full suite runs nightly, ADR-0048; CI smoke job 5.6-6.3 min on ubuntu-latest, stack ready in about 98 s) | Tests tagged `@smoke` (11): the brewer sign-up path and journeys J1-J5 (organizer login, judge applications, beers step, tables, offline, discrepancy, close, dispatch, organizer isolation) plus the judge-route a11y test. 356-388 s wall |
| E2E on a running stack | `npm run e2e` | Same suite, no stack handling; if the stack is not running every test fails on its first navigation |
| E2E script tests | `npm run test:scripts` | `node:test` for `scripts/e2e-stack.mjs` (args, stop command per platform, readiness summary, defaults) |

E2E support helpers in `e2e/support/`: `env` (origins, env overrides), `mailpit`, `board`, `api`, `offline`, `keycloak-admin`, `organizer-wizard`, `auth`, `judges` (judges apply and are accepted), `brewers` (brewers register beers), `payments` (simulated provider), `sign-up` (Keycloak registration form).
| Performance | `k6 run tests/perf/api-budgets.js`, `npm run build:budget` | API p95 budgets (needs a bearer token); gzip initial-bundle gate. The three progress reads, measured once with 20 tables × 5 judges × 12 beers: p95 53 / 41 / 31 ms (in-process host, Testcontainers Postgres), not with k6 |
| Lint/format | `ng lint`, `npm run format:check`, `dotnet format --verify-no-changes` | CI gates |
| Infra | `terraform test` in each environment root and module (Azure: `infra/azure/environments/prod`, `infra/azure/modules/*`, `infra/shared/modules/{neon,cloudamqp}`; AWS: `infra/aws/environments/prod`, `infra/aws/modules/*`), `Invoke-Pester infra/azure/scripts/tests, infra/aws/scripts/tests`, `version.test.sh`, `DaprSecretsEnv.test.sh`, `RealmProd.test.sh`, `ApiAdminSecretGuard.test.sh` | Terraform image/naming rules, teardown logic, release versioning, Keycloak secret loader, production realm derivation, admin-secret guard |

## Known gaps and debt

- **Proxy hop count unverified** (ADR-0053): 3 is deduced from platform documentation. Run the post-deploy check
  in `Docs/deployment/{azure,aws}.md`. In Azure, a workload inside the Container Apps environment that skips
  nginx can choose its own client address.
- **Stripe webhook not configured**: the endpoint must send the `checkout.session.*` events
  (`Docs/deployment/<cloud>.md`). Without them payments expire although the brewer was charged, and nobody is told.
  Stripe retries a refused delivery for up to three days only.
- **`RefundDue` never changes**: BirraPoint does not read refunds, so it stays after the organizer returned the money.
  The organizer sees it as "Pendiente de devolver" in the beers step and in the exported file, also after the refund.
- **Withdrawn beers**: a withdrawal is final; neither it nor an edit sends an email.
- **Privacy text is provisional** (`features/registration/beer-registration/privacy-text.ts`, consent version
  `provisional-2`). The final legal text is needed before production; changing it needs a new version in the PWA and in
  `PrivacyText`.
- **Erasure**: logs, traces, backups and database branches are not rewritten, and repeating
  erasures after a restore is manual (`Docs/deployment/azure.md`). What is kept for payments needs a legal review.
- **Beer registration and payments have no rate limit of their own**: only the maximum of 10 beers per brewer and
  competition bounds them. A brewer can hold places without paying by cancelling and registering again (ADR-0052).
- **Judge allergies**: the consent text is provisional (`shared/judges/allergy-consent-text.ts`, version
  `provisional-2`, also in `AllergyConsentText`) and needs the final legal text before production. The data stays in
  finished competitions until the judge erases their data. Withdrawn and rejected applications keep it too:
  the organizer no longer receives it, but the judge can clear it there only by erasing all their data. Answering is optional: no mark does not mean no
  allergies. No automated check covers their absence from application logs.
- **Payments unverified**: nothing has run against real Stripe, only a stub HTTP handler and the simulated provider.
  Account creation with Accounts v2, the v1 `account.updated` and `checkout.session.*` notifications of such an account,
  the local `stripe listen` procedure (`quickstart.md`) and the deployed webhook endpoint need a Stripe test account with
  Connect. Check it before the first release with prices.
- **Disconnected Stripe account**: an organizer can disconnect BirraPoint from their own Stripe Dashboard. The API ignores
  `account.application.deauthorized` and can no longer read the account, so the stored status stays "can charge".
  A price and publishing are still accepted, and registrations fail with `503 payments-unavailable`.
- **Publish/edit race**: clearing the registration dates at the same instant as publishing can leave a published
  competition without a window. It shows as closed; the organizer can set the dates again.
- **SC-010 usability study** (judge scoring flow, human participants) was never run.
- **App defects the E2E suite works around or skips**: #173 a table created before the board's initial load disappears (tests wait for
  the board load).
- **Hub authorization**: `CompetitionHub` join authorization is covered (ADR-0043).
- **Health/telemetry**: `/alive` (no DB) and `/health` (incl. `db` check) are mapped anonymously in all environments (ADR-0028). ACA API probes use `/alive` (startup 250 s); AWS API has no probe. Cloud telemetry is platform-collected console logs; metrics/traces only if an OTLP endpoint is set (FR-048, spec clarification 2026-10-11); ACA/ECS visibility is unvalidated. Keycloak ACA startup probe threshold 30 exceeds the ACA maximum of 10.
- **Probes no longer reflect DB reachability** (Keycloak ACA probe, AWS ALB check use `/health/live`; ADR-0025). Keycloak runs one replica (`KC_CACHE=local`): AWS deploys stop-then-start (short Keycloak outage); Azure revisions overlap during a deploy, so an in-progress login or Admin-API password reset can hit the other node. Deploy outside live events. Neon billing behaviour and the probes are unverified on real accounts.
- **Single API replica**: scaling out needs a SignalR backplane and a migration job (consumers are multi-replica safe: row locks and idempotent steps, ADR-0047).
- **Keycloak**: JDBC uses `sslmode=require` (API uses `VerifyFull`). The password policy is
  limited to length and username/email rules (ADR-0026).
- **Messaging**: CloudAMQP is untested until a human applies the infrastructure (certificate, region, queue expiry), and so is stopping an Azure revision before a change of transport. Nothing enforces draining the broker before going back to PostgreSQL. Faulted messages go to the `_error` queues, which have no alert (the RabbitMQ console lists them; the PostgreSQL transport has no UI). They keep the text of
  the exception, so an exception thrown in a consumer must not carry personal data (ADR-0058).
- **Monitor "Order fixed by"** note comes only from the live event; no REST backfill.
- **Outbox rows** rejected definitively before ever persisting keep retrying with no UI to discard
  them.
- **Offline cold reload** is not provable in the dev-mode E2E harness (service worker disabled);
  no WebKit project in Playwright yet (iOS Safari is the offline target).
- **Lighthouse TTI** (< 3 s on 4G) not measured: every route needs login first.
- **Descriptor labels** in the results PDF are English tokens, not localized.
- **Line endings**: `.gitattributes` pins LF only for container-executed files and the BJCP JSON.

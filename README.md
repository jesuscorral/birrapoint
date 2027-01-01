# BirraPoint

Progressive web app for running beer competitions with blind tastings (*catas a ciegas*).

## What it does

- **Organizers** create a competition in a six-step wizard: details, categories and allowed BJCP
  2021 styles, beers that brewers register from the public page, judges who apply
  there and are accepted or rejected, and tasting tables with conflict-of-interest protection.
- **Judges** see only blind codes and styles, fix a shared tasting order per table, and fill a
  BJCP score sheet (capped sections, structured descriptors) that works **offline** and syncs
  exactly once when back online.
- Totals more than 7 points apart raise a **discrepancy** that the judges involved must resolve
  before closing the table. Closed tables are immutable; only audited organizer corrections are
  allowed.
- A **live dashboard** shows progress per table, with an audit view of every evaluation and live
  judge removal.
- **Finalizing** generates one PDF per entry and a results ZIP, then emails every participant their
  sheets, with per-recipient status and retry.

Out of scope: Best of Show and tie-breaks (only a `NotValidForBos` flag is recorded).

## Tech stack

| Layer | Technology |
|---|---|
| Backend | .NET 10 / C# 14, ASP.NET Core Minimal APIs, vertical slices + MediatR, EF Core + PostgreSQL 16, SignalR, QuestPDF, MailKit |
| Frontend | Angular 20 (standalone + Signals), PWA, Dexie (IndexedDB) offline engine, Tailwind CSS |
| Identity | Keycloak (OIDC, Authorization Code + PKCE), roles `ORGANIZER` / `JUDGE` / `BREWER`, granted by the sign-up path |
| Messaging | MassTransit with outbox/inbox; RabbitMQ or PostgreSQL transport (ADR-0059) |
| Local | .NET Aspire (PostgreSQL, RabbitMQ, Keycloak, Mailpit, API, PWA) |
| Cloud | Azure Container Apps, Key Vault + Dapr, Neon PostgreSQL, CloudAMQP, Terraform, images on Docker Hub, GitHub Actions |
| Testing | xUnit + Testcontainers, Jest, Playwright + axe-core, k6 |

## Run locally

Prerequisites: Docker Desktop, .NET 10 SDK, Node.js 24+.

```bash
dotnet run --project src/Aspire/BirraPoint.AppHost
```

This starts the whole stack. The PWA runs at <http://localhost:4200> (seeded login
`organizer` / `organizer`), Keycloak at <http://localhost:8081> and Mailpit at
<http://localhost:8025>. The Aspire dashboard URL is printed on startup; the RabbitMQ console opens from it.

Tests: `dotnet test BirraPoint.sln` · `cd src/Birrapoint.Web && npx jest` · `cd src/Birrapoint.Web && npm run e2e:stack` (starts the Aspire stack if needed; `e2e:smoke` for the smoke subset)
(E2E needs the running stack).

## Deploy to Azure or AWS

BirraPoint deploys to Azure or to AWS, one cloud per deployment (ADR-0023). Both are implemented
(`infra/azure/`, `infra/aws/`); the sections below cover Azure, then AWS.

One-time prerequisites: Azure CLI logged in as Owner (or Contributor + User Access Administrator),
Terraform ≥ 1.9, a Neon API key, a CloudAMQP API key, the non-secret inputs in `infra/azure/environments/prod/prod.tfvars`
(set `image_namespace` and the SMTP host/sender) and the secrets in the git-ignored `infra/azure/environments/prod/terraform.tfvars` (or `TF_VAR_*`; see
"Secrets and variables" in the guide). Images are built by CI; no local Docker is needed.

Deployment is Terraform only (ADR-0022); state is in HCP Terraform (workspace in Local execution
mode: `TF_CLOUD_ORGANIZATION`, `TF_WORKSPACE`, `terraform login`).

```bash
export NEON_API_KEY=<key> CLOUDAMQP_APIKEY=<key>
terraform -chdir=infra/azure/environments/prod init
terraform -chdir=infra/azure/environments/prod apply -var-file=prod.tfvars -var release_version=1.2.3   # release images
terraform -chdir=infra/azure/environments/prod apply -var-file=prod.tfvars -var release_version=latest   # CI images
./infra/azure/scripts/teardown.ps1 [-WhatIf]                                 # removes everything, data included
```

Releases and production deployments run from GitHub Actions:

```bash
gh workflow run release.yml -f ref=main -f bump=patch   # publish version.txt's X.Y.Z
gh workflow run deploy-azure.yml -f version=X.Y.Z       # apply it to Azure (approval required)
```

Details: [`Docs/deployment/azure.md`](./Docs/deployment/azure.md)
(shared CI setup: [`Docs/deployment/ci-setup.md`](./Docs/deployment/ci-setup.md)).

### AWS

Same flow with its own Terraform root, HCP workspace and workflow. Prerequisites: AWS CLI signed in,
Terraform >= 1.9, a Neon API key, a CloudAMQP API key; inputs in `infra/aws/environments/prod/prod.tfvars` and
`infra/aws/environments/prod/terraform.tfvars` (git-ignored, secrets only; or `TF_VAR_*`).

```bash
terraform -chdir=infra/aws/environments/prod init
terraform -chdir=infra/aws/environments/prod apply -var-file=prod.tfvars -var release_version=X.Y.Z
gh workflow run deploy-aws.yml -f version=X.Y.Z   # apply from GitHub Actions (approval required)
./infra/aws/scripts/teardown.ps1 [-WhatIf]        # removes everything, data included
```

Details: [`Docs/deployment/aws.md`](./Docs/deployment/aws.md). Not yet applied to a real
account.

## Documentation

- [`specs/001-birrapoint-mvp/`](./specs/001-birrapoint-mvp/) — baseline specification, data model and
  living API/SignalR contracts (source of truth). Each later feature has its own `specs/NNN-<slug>/`.
- [`Docs/arquitectura_viva.md`](./Docs/arquitectura_viva.md) — current architecture.
- [`Docs/adrs/`](./Docs/adrs/) — architecture decision records.
- [`Docs/design/design-system.md`](./Docs/design/design-system.md) — design tokens and shared components.
- [`Docs/design/keycloak-theme.md`](./Docs/design/keycloak-theme.md) — Keycloak login theme.
- [`Docs/deployment/`](./Docs/deployment/) — per-cloud deployment guides (`azure.md`, `aws.md`), shared CI setup, Keycloak administration.
- [`CLAUDE.md`](./CLAUDE.md) — development guide: commands, conventions, invariants, workflow.

## Contributing

Open a **Feature** issue (template: what and why, done when). It lands on the
[project board](https://github.com/users/jesuscorral/projects/10); `/deliver <issue>` in Claude Code
then specifies, plans and implements it spec-driven and opens a PR that closes the issue (ADR-0040).

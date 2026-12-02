# BirraPoint — cloud deployment (Terraform → Azure Container Apps + Neon)

Constitution v1.5.1, research R-17/R-18/R-19/R-21, ADR-0016/ADR-0017/ADR-0021/ADR-0022/ADR-0023, FR-043–FR-047, SC-011.

First deploy from scratch? Follow the end-to-end checklist in [`infra/azure/deployment-runbook.md`](../deployment-runbook.md) (accounts, keys, order).

Layout (FR-113): the Terraform root of an environment is `infra/azure/environments/<env>` (providers, backend, variables, wiring and
its tests); it composes the modules `infra/azure/modules/{platform,key-vault,container-app}` and the Neon module shared with AWS,
`infra/shared/modules/neon`. Teardown lives in `infra/azure/scripts`.

## Topology

```text
                     Internet
          ┌─────────────┴──────────────┐
   https  │                            │ https
  ┌───────▼─────────────┐   ┌──────────▼──────────┐
  │ birrapoint-prod-web │   │ birrapoint-prod-kc  │  Keycloak 26 (realm imported on first
  │ nginx: PWA +        │   │ external ingress    │  start) + Dapr sidecar
  │ /api,/hubs proxy    │   └──────────┬──────────┘──────────────┐
  └───────┬─────────────┘              │ secrets (Dapr)          │ direct endpoint
          │ https (internal only)      ▼                         │
  ┌───────▼─────────────┐   ┌─────────────────────┐   ┌──────────▼──────────────┐
  │ birrapoint-prod-api │──▶│ birrapoint-prod-kv  │   │ Neon project            │
  │ 1 replica + Dapr    │   │ Key Vault (RBAC)    │   │ birrapoint-prod-neon    │
  │ sidecar             │   └─────────────────────┘   │  db `birrapoint` (API)  │
  └───────┬─────────────┘  secrets (Dapr)             │  db `keycloak`          │
          └──────── pooled endpoint (migrations: direct) ▶                      │
   birrapoint-prod-cae (Container Apps environment)    └─────────────────────────┘
   + birrapoint-prod-log (Log Analytics), all in       outside Azure (R-18)
   birrapoint-prod-rg
```

- **Naming** (ADR-0021): every resource is `birrapoint-<environment>-<acronym>`, the environment
  lower-cased (`environment` variable, default `PROD`): `-rg` resource group,
  `-log` Log Analytics, `-cae` Container Apps environment, `-kv` Key Vault, `-api` / `-web` /
  `-kc` Container Apps, `-neon` Neon project. The environment is 2-10 letters/digits (Key Vault
  names are limited to 24 characters and globally unique). If `birrapoint-<env>-kv` is already
  taken in another subscription, set `key_vault_name` in `terraform.tfvars`.

- **Images** come from Docker Hub and are never built by the deployment: CI publishes
  `<namespace>/birrapoint-api|web|keycloak:latest` on every merge to `main`, the release pipeline
  publishes immutable `<namespace>/birrapoint-*-release:X.Y.Z` (FR-064). None
  contains secrets or environment-specific configuration (FR-043). The web image renders
  `/config.json` and its nginx upstream from env vars at start; the Keycloak realm resolves its
  `${VAR:default}` placeholders at import; the API reads its configuration from env vars and its
  secrets from Key Vault (below).
- **The API is not publicly reachable.** Browsers only talk to the web app (same origin, no
  CORS) and to Keycloak.
- **The API runs exactly one replica**: SignalR has no backplane. The `DispatchJob` queue itself is
  multi-worker safe (lease + `SKIP LOCKED`, ADR-0024). Scaling out requires a backplane first.
- **Secrets** (Neon credentials, Keycloak bootstrap admin password, API admin-client secret,
  SMTP password) live in **Key Vault** `birrapoint-<env>-kv` (and in
  Terraform's state in HCP, which writes them; the generated ones come from `random_password`).
  No app receives a secret as a setting (ADR-0021):
  - every Container App has a **system-assigned managed identity**, and each identity holds the
    read-only `Key Vault Secrets User` role **per secret**: only on the secrets its app uses
    (`app_secret_names` in `infra/azure/modules/key-vault/main.tf`). The web app has no secret, so it has no grant;
  - a **Dapr secret store component** (`secretstore`, type `secretstores.azure.keyvault`, scoped to
    the API and Keycloak) reads the vault with the calling app's identity;
  - the **API** loads `ConnectionStrings--db`, `ConnectionStrings--dbDirect`,
    `Keycloak--AdminClientSecret` and (optional) `Smtp--Password` at startup through the Dapr .NET
    configuration provider (`Dapr__SecretStore`; `--` maps to the `:` configuration separator);
  - **Keycloak**'s image entrypoint loads the secrets listed in `DAPR_SECRETS`
    (`ENV_VAR=secret-name`) from the sidecar before starting Keycloak
    (`infra/keycloak/dapr-secrets/`).

  Only the Docker Hub pull token stays a Container Apps registry secret: the platform needs it to
  pull the image, before any sidecar exists. Rotating a secret: change it in Key Vault (or let
  Terraform do it), then restart the app's revision — secrets are read once at startup.

## Prerequisites (one-time)

| What | How |
|---|---|
| Azure subscription + CLI | `az login` as **Owner** (or Contributor + User Access Administrator) of the subscription: Terraform creates role assignments on the Key Vault. The subscription is `ARM_SUBSCRIPTION_ID` or the `az login` default. More than one operator (or a CI identity)? Put an Entra group with all of them in `key_vault_secrets_officer_principal_ids`: only identities with Secrets Officer on the vault can refresh its secrets, so anyone else's plan/apply/destroy fails with 403 |
| Terraform ≥ 1.9 | <https://developer.hashicorp.com/terraform/install> |
| HCP Terraform workspace | One workspace per environment, **execution mode Local** (HCP only stores the state). `export TF_CLOUD_ORGANIZATION=<org> TF_WORKSPACE=<workspace>`, then `terraform login` (or `TF_TOKEN_app_terraform_io`) |
| Docker Hub images | Published by GitHub Actions (`ci.yml` for `latest`, `release.yml` for `X.Y.Z`); no local Docker needed |
| Neon account + API key | Neon console → Account settings → API keys; `export NEON_API_KEY=...`. If your Neon account uses organizations (Neon answers `org_id is required`) also `export TF_VAR_neon_org_id=org-...` from the organization settings (an account identifier, deliberately not committed) |
| SMTP relay | Any provider with SMTP credentials and a verified sender address |
| Environment file | `infra/azure/environments/<env>/<env>.tfvars` is committed and holds every non-secret input (shared with `deploy-azure.yml`): set `image_namespace` and the `smtp_*` placeholders before the first deploy |
| Secrets file | `cp infra/azure/terraform/terraform.tfvars.example infra/azure/environments/prod/terraform.tfvars` (gitignored): `smtp_password`, `dockerhub_username` + `dockerhub_token` (both required); or `TF_VAR_*` environment variables |

`dockerhub_username` and a **read-only** access token in `dockerhub_token` are mandatory (empty or
blank values fail variable validation): the apps always pull with Docker Hub credentials, stored as
Container App secrets.

## Deploy

```bash
az login && terraform login
export TF_CLOUD_ORGANIZATION=<org> TF_WORKSPACE=<workspace> NEON_API_KEY=<key>
terraform -chdir=infra/azure/environments/prod init
terraform -chdir=infra/azure/environments/prod apply -var-file=prod.tfvars -var release_version=0.3.1
terraform -chdir=infra/azure/environments/prod apply -var-file=prod.tfvars -var release_version=0.3.1 -var keycloak_version=0.3.0
terraform -chdir=infra/azure/environments/prod apply -var-file=prod.tfvars -var release_version=latest   # CI images
terraform -chdir=infra/azure/environments/prod plan  -var-file=prod.tfvars -var release_version=0.3.1    # preview
```

The environment file is the same one `deploy-azure.yml` loads, so a local and a CI apply use identical
non-secret inputs. `release_version` has no default (it must be explicit, so an apply never rolls
to `latest` by accident); each component's image is chosen
independently: `api_version`, `web_version`, `keycloak_version` override it. `X.Y.Z` deploys `<ns>/birrapoint-<component>-release:X.Y.Z`, `latest` deploys
`<ns>/birrapoint-<component>:latest`.

Terraform owns the running image (ADR-0022): changing a version and applying creates a new
revision of that app; rollback is an apply with the previous version. **`latest` on an existing
environment does not re-pull**, because the template does not change; use release versions to
update. The API migrates the database on startup. A local apply has no revision health gate;
`deploy-azure.yml` adds one after its apply (`.github/scripts/wait-revisions.sh`), so check the
revisions yourself (`az containerapp revision list`) after a local rollout.

Environment guard: the HCP workspace (`TF_WORKSPACE`) must hold the environment you deploy or
tear down. `deploy-azure.yml` and `teardown.ps1` read `terraform output -raw environment` after `init`
and stop when it differs (an empty state is allowed).

On a first apply Terraform waits ~90 s after granting `Key Vault Secrets Officer`, for the role to
reach the vault, before writing the secrets. The apps' own role assignments can only be created
once the apps (and so their identities) exist, so a brand-new app's first revision may start
before it can read its secrets. Terraform then waits another ~120 s for those roles to propagate.
The API retries refused reads for ~2.5 min and Keycloak's loader for 180 s. A brand-new
environment's first apply therefore takes several minutes longer.

Outputs: `web_url`, `keycloak_url`.

### Tests

`terraform -chdir=infra/azure/environments/prod test` (mocked providers, no credentials) covers image resolution,
version validation, naming and the absence of a deploy-client secret. Teardown logic is covered by
Pester (`infra/azure/scripts/tests`, Pester 5+; Windows PowerShell 5.1 ships 3.4, which cannot run them):

```powershell
Install-Module Pester -MinimumVersion 5.0 -Scope CurrentUser -SkipPublisherCheck   # once
Invoke-Pester infra/azure/scripts/tests
```

Both run in `infra.yml` when `infra/**` changes. `deploy-azure.yml` runs the same `init` + `apply` with
the release versions through Azure OIDC; its one-time setup (HCP token, Azure identity, secrets,
`azure-production` environment) is in [`infra/azure/github-actions-setup.md`](../github-actions-setup.md).

First start takes a few minutes: Keycloak creates its schema on Neon and imports the realm, and
the API applies EF Core migrations (including the BJCP catalog seed) before serving.

The production Keycloak has no admin console (Admin REST API only). The temporary bootstrap admin
(user `admin`, password from `terraform -chdir=infra/azure/environments/prod output -raw keycloak_admin_password`)
must be replaced by a permanent one: [`../../keycloak/admin-runbook.md`](../../keycloak/admin-runbook.md).

There is **no seeded organizer account** in production (the image strips the local-dev
`organizer`/`organizer` user); organizers self-register from the login page.

## Restore — Neon point-in-time recovery (FR-047)

There is no self-managed backup job. Neon keeps a write-ahead-log history for
`neon_history_retention_seconds` (default 21600 s = 6 hours, the free-plan maximum; raise it on a paid plan)
and can restore any moment inside that window:

1. Neon console → project `birrapoint-prod-neon` (id: `terraform output neon_project_id`) → **Restore**.
2. Pick branch `main` and the timestamp to restore to, then confirm. Neon keeps a backup
   branch of the pre-restore state, so the restore itself is reversible.
3. Both databases (`birrapoint` and `keycloak`) live on that branch and are restored together,
   which keeps application data and Keycloak user ids consistent.
4. Restart the API and Keycloak revisions so they drop pooled connections:
   `az containerapp revision restart` for `birrapoint-prod-api` and `birrapoint-prod-kc`.

PITR only works while the Neon project exists: `teardown.ps1` deletes it, so nothing can be
restored afterwards.

For a non-destructive check first, create a branch from a past timestamp (Neon console →
Branches → New branch → "Past data") and inspect it with `psql` before restoring `main`.

## Tear down

```powershell
$env:NEON_API_KEY = "<key>"   # plus TF_CLOUD_ORGANIZATION, TF_WORKSPACE and a Terraform login
./infra/azure/scripts/teardown.ps1 -WhatIf  # preview, changes nothing
./infra/azure/scripts/teardown.ps1          # wipes everything; asks to type the resource group name (-Force skips it)
```

Always a full wipe, **data included**; the next deploy starts from scratch (ADR-0022):

1. `terraform init` against the HCP workspace and a guard (the workspace must hold the requested
   environment or be empty, otherwise nothing is changed), then, after the confirmation,
   `terraform destroy` of everything Terraform
   manages: Container Apps, environment, Log Analytics, Key Vault (purged), role assignments and the
   Neon project;
2. a sweep of whatever remains, found by name: Log Analytics purge and `az group delete` of
   `birrapoint-<env>-rg`, purge of the soft-deleted Key Vault, deletion of the Neon project whose
   id is in the Terraform state (`terraform output neon_project_id`), after the Neon API confirms
   its name is exactly `birrapoint-<env>-neon`. Neon is never selected by name alone, because the
   account is shared with the AWS deployment (`birrapoint-<env>-aws-neon`): with an empty state the
   script only reports name matches, and `-NeonProjectId <id>` deletes one (its name must still match);
3. removal of the local `infra/azure/environments/prod/.terraform` and a final verification.

Pass `-Environment` for an environment other than `PROD` (its `environments/<env>/<env>.tfvars` is used), `-NeonOrgId` for the Neon organization (default:
`TF_VAR_neon_org_id`, then the API key's only organization). Docker Hub images, GitHub secrets and the HCP workspace itself are not
touched. The script is idempotent: re-run it after a partial failure. Log Analytics and Key Vault
are purged, not soft-deleted (`permanently_delete_on_destroy`, `purge_soft_delete_on_destroy`), so
a redeploy never collides with them (the vault's name is globally unique). The same provider
setting purges Log Analytics immediately if Terraform ever *replaces* the workspace during a
normal apply.

The realm is imported on the first start of a brand-new environment with the right `SPA_URL`, so
no Keycloak client needs fixing after a redeploy.

## State from before ADR-0022

Environments deployed with `deploy.ps1` keep their state in an Azure Storage account
(`birrapoint-<env>-tfstate-rg`). Either remove them with the previous version of `teardown.ps1`
(`git show <old-commit>:infra/teardown.ps1`) and deploy fresh, or move the state with
`terraform init -migrate-state` after pointing a local `backend "azurerm"` block at it.

## Neon compute budget

Neon Free gives each project 100 CU-hours of compute per month (0.25 CU for about 400 h). When it
is exhausted the compute is **suspended until the next billing period or an upgrade** (data is
kept, but the API and Keycloak cannot reach the database). Free also fixes scale-to-zero at 5
minutes of inactivity (no active queries; idle connections alone should not keep it awake, per
Neon's docs - confirm in the console, Monitoring). Launch ($0.106/CU-hour) can disable scale-to-zero
and has no monthly cap. The project pins a 0.25 CU floor (`primary_compute` in `infra/shared/modules/neon/main.tf`).

Wake sources, and what this deployment does about each:

| Source | Effect | Mitigation |
|---|---|---|
| DispatchWorker safety-net poll | one wake per interval; every 30 s would keep compute on 24/7 (about 182 CU-h/month at 0.25 CU) | `dispatch_poll_interval`, default `01:00:00` |
| Keycloak cluster discovery (default `ispn` cache, JDBC_PING) | measured on Keycloak 26.2: a `SELECT ... FROM JGROUPS_PING` every 30-40 s; the longest quiet gap in 37 min was 65 s, so compute never suspends (24/7: about 182 CU-h/month, above the Free cap) | the image sets `KC_CACHE=local` (build and run time; `infra/keycloak/Dockerfile`). Single replica only: more than one needs `ispn` again |
| Keycloak pool validation (Quarkus Agroal default: idle connections validated every 2 min) | measured: `state_change` of every pooled connection moves every 2 min even with no queries logged, which alone keeps a 5 min suspend timer from firing | `infra/keycloak/quarkus.properties` (copied to `conf/quarkus.properties`): background validation off, validation on borrow for connections idle over 5 s, so the connection Neon closed on suspend is replaced instead of failing the first request (measured: without it, HTTP 500 after a server-side disconnect) |
| Keycloak housekeeping task (expired revoked tokens, events, sessions; default every 900 s) | measured every 15 min; each run wakes compute for at least its 5 min suspend delay | `KC_SPI_SCHEDULED_INTERVAL=21600` (6 h; seconds). Works in 26.2 (debug log shows the interval) but is not listed by `kc.sh start --help-all`; re-check on a Keycloak upgrade |
| Keycloak health check | `/health/ready` validates the pooled DB connections on every call (measured, Keycloak 26.2: `/health/live` and `/health/started` do not touch the DB) | the ACA readiness probe uses `/health/live`; the lost signal is "database unreachable" in the probe (Keycloak still fails requests itself) |
| Real traffic (organizers, judges, offline sync) | active time during use | none; this is the point of the database |

Estimate with the defaults and an idle system, assuming each wake costs about 5.5 min of compute
(the 5 min suspend delay plus the work): 4 Keycloak housekeeping wakes a day is about 3 CU-h/month,
the hourly poll up to about 16 CU-h, so roughly 20 CU-h of the 100 free. Without the Keycloak
settings above (image defaults) compute never suspends: about 182 CU-h/month. Method: Keycloak 26.2
on Postgres 16 in Docker, idle, `pg_stat_activity` sampled every 30 s plus `log_statement=all`;
the Neon billing side (what counts as activity, per-wake cost) is not measured here - confirm in the
console, Monitoring, CU-hours. A busy event week uses more.

**Recommendation.** Free plan works for low traffic and idle periods with the 1 h poll. A paid
plan (Launch) is a **prerequisite for a live competition period** or any guaranteed availability:
a suspended compute means no logins and no evaluations until the next period. Check the Neon
console, Monitoring, CU-hours, before an event.

Change the poll with the `dispatch_poll_interval` variable (TimeSpan `hh:mm:ss`, `00:00:01` to
`23:59:59`, passed to the API as `Dispatch__SafetyNetPollInterval`), e.g. in
`prod.tfvars`: `dispatch_poll_interval = "00:05:00"` for faster recovery of missed
dispatch wake-ups on a paid plan, then apply as usual.

## Known limitations

- Default `*.azurecontainerapps.io` host names; no custom domain yet.
- **Key Vault is reachable over its public endpoint** (Azure RBAC still required): the Container
  Apps environment has no virtual network, so there is no private endpoint yet.
- **Secrets are read once at startup**: a rotated secret reaches an app on its next revision or
  restart.
- **Realm changes after the first start are not applied.** `--import-realm` skips a realm that
  already exists, so rotating `random_password.api_admin_client_secret` or changing the web URL
  (e.g. a custom domain) does not reach Keycloak — update the client through the Admin REST API too ([`admin-runbook.md`](../../keycloak/admin-runbook.md)),
  or judge provisioning / login redirects break.
- **Revision rollout overlap.** Even in `Single` revision mode ACA briefly runs the old and the
  new API revision together, and both may run the DispatchJob worker. Jobs are claimed
  atomically with a lease (ADR-0024), so a job in flight is not run twice; if the old revision is
  stopped mid-job, the new one recovers it once the lease (default 2 min) expires. Exception: the
  first deploy of the lease change itself, whose old revision claims without a lease — deploy it
  while no competition is being finalized.
- **Keycloak hardening**: brute-force detection, password policy, `verifyEmail` (needs a working
  SMTP relay) and no admin console are baked into the image; details and the bootstrap-admin
  replacement in [`../../keycloak/admin-runbook.md`](../../keycloak/admin-runbook.md). The realm is
  imported once, so an existing environment keeps its old realm settings.
- **Docker Hub rate limits.** Anonymous pulls from ACA's shared outbound IPs can be throttled, so
  `dockerhub_username` + a read-only `dockerhub_token` are mandatory and always wired into the
  Container Apps registry configuration, public repositories included.
- **Neon compute.** With the defaults compute wakes about 30 times a day (see "Neon compute
  budget"); a shorter `dispatch_poll_interval`, a second Keycloak replica or a changed Keycloak
  image setting can keep it awake around the clock, above the free plan's monthly allowance.
- **API health probes.** The API container has explicit startup, readiness and liveness HTTP
  probes on `/alive` (port 8080), which has no dependencies. Never probe `/health`: it includes a
  Postgres check and would keep the Neon compute awake 24/7 (ADR-0025); use it only for manual
  diagnostics (`curl https://<internal fqdn>/health` from inside the environment; it wakes Neon and
  answers 503 when the database is unreachable). ACA caps a probe's failure threshold at 10, so the
  startup budget is 10 x 25 s = 250 s (migrations on start plus Dapr secret retries, ~200 s worst
  case). Rollout semantics: before, ACA's default TCP probe only proved the port was open; now a
  revision whose app does not answer `/alive` stays unready, so `wait-revisions.sh` (latest revision
  == latest ready revision, healthy) fails the deploy instead of passing on an open port, and in
  Single revision mode traffic stays on the previous revision. A hung process is restarted by the
  liveness probe.
- **Telemetry today.** Console logs go to Log Analytics. The API exports OpenTelemetry (OTLP) only
  when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; none is configured in the cloud, and no paid telemetry
  resource (Application Insights, managed collectors) is created. Validating logs and the probes in
  ACA is still pending.
- Keycloak's JDBC connection uses `sslmode=require` (encrypted, server certificate not
  verified); the API's Npgsql connections use `VerifyFull`.

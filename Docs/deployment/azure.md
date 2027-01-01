# Deployment on Azure (Terraform → Azure Container Apps + Neon + CloudAMQP)

Constitution v1.5.1, research R-17/R-18/R-19/R-21, ADR-0016/ADR-0017/ADR-0021/ADR-0022/ADR-0023/ADR-0046, FR-043–FR-047, FR-064, SC-011.

## Overview

This is the end-to-end guide to deploy BirraPoint to **Azure** from scratch, and to operate it
afterwards. The AWS equivalent is [`aws.md`](aws.md); the two deployments are independent (own environment
root, HCP workspace, GitHub environment and teardown). What both clouds share (Docker Hub, release bot,
workflow overview) is in [`ci-setup.md`](ci-setup.md).

There are two phases:

- **Phase A**: the first deploy, from your workstation with your own `az login`.
- **Phase B**: every later deploy, through `deploy-azure.yml` in GitHub Actions.

Both run the same `terraform apply` against the same HCP Terraform state, with the same committed
`infra/azure/environments/prod/prod.tfvars`.

### Topology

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
   API ── amqps ──▶ birrapoint-prod-amqp (CloudAMQP, outside Azure)
```

- **Naming** (ADR-0021): every resource is `birrapoint-<environment>-<acronym>`, the environment
  lower-cased (`environment` variable, default `PROD`): `-rg` resource group,
  `-log` Log Analytics, `-cae` Container Apps environment, `-kv` Key Vault, `-api` / `-web` /
  `-kc` Container Apps, `-neon` Neon project, `-amqp` CloudAMQP instance. The environment is 2-10 letters/digits (Key Vault
  names are limited to 24 characters and globally unique). If `birrapoint-<env>-kv` is already
  taken in another subscription, set `key_vault_name` in the environment's `<env>.tfvars`.
- **Images** come from Docker Hub and are never built by the deployment: CI publishes
  `<namespace>/birrapoint-api|web|keycloak:latest` on every merge to `main`, the release pipeline
  publishes immutable `<namespace>/birrapoint-*-release:X.Y.Z` (FR-064). None
  contains secrets or environment-specific configuration (FR-043). The web image renders
  `/config.json` and its nginx upstream from env vars at start; the Keycloak realm resolves its
  `${VAR:default}` placeholders at import; the API reads its configuration from env vars and its
  secrets from Key Vault (below).
- **The API is not publicly reachable.** Browsers only talk to the web app (same origin, no
  CORS) and to Keycloak.
- **The API runs exactly one replica**: SignalR has no backplane. Messaging consumers are multi-replica safe (ADR-0047). Scaling out requires a backplane first.
- **Messaging** goes through a managed RabbitMQ broker by default (ADR-0059): see [Message broker](#message-broker).
- **Secrets** (Neon credentials, broker address, Keycloak bootstrap admin password, API admin-client secret,
  SMTP password and the optional [payment secrets](#payment-secrets-optional)) live in **Key Vault** `birrapoint-<env>-kv` (and in
  Terraform's state in HCP, which writes them; the generated ones come from `random_password`).
  No app receives a secret as a setting (ADR-0021):
  - every Container App has a **system-assigned managed identity**, and each identity holds the
    read-only `Key Vault Secrets User` role **per secret**: only on the secrets its app uses
    (`app_secret_names` in `infra/azure/modules/key-vault/main.tf`). The web app has no secret, so it has no grant;
  - a **Dapr secret store component** (`secretstore`, type `secretstores.azure.keyvault`, scoped to
    the API and Keycloak) reads the vault with the calling app's identity;
  - the **API** loads `ConnectionStrings--db`, `ConnectionStrings--dbDirect`,
    `ConnectionStrings--rabbitmq`, `Keycloak--AdminClientSecret` and (optional) `Smtp--Password`, `Stripe--SecretKey` and
    `Stripe--WebhookSecret` at startup through the Dapr .NET
    configuration provider (`Dapr__SecretStore`; `--` maps to the `:` configuration separator);
  - **Keycloak**'s image entrypoint loads the secrets listed in `DAPR_SECRETS`
    (`ENV_VAR=secret-name`) from the sidecar before starting Keycloak
    (`infra/keycloak/dapr-secrets/`).

  Only the Docker Hub pull token stays a Container Apps registry secret: the platform needs it to
  pull the image, before any sidecar exists. Rotating a secret: change it in Key Vault (or let
  Terraform do it), then restart the app's revision, because secrets are read once at startup.

## Prerequisites

### Accounts and credentials

Create them in this order.

| # | Service | What to create | Used by | Where it goes |
|---|---|---|---|---|
| 1 | **Azure** | A subscription where you are **Owner** (or Contributor + User Access Administrator): Terraform creates role assignments on the Key Vault | Terraform (resources + role assignments) | `az login`; `ARM_SUBSCRIPTION_ID` (or the `az login` default) |
| 2 | **HCP Terraform** (free) | Organization + one workspace per environment, execution mode **Local** (see [Infrastructure state](#infrastructure-state)) | Terraform state | `TF_CLOUD_ORGANIZATION`, `TF_WORKSPACE` |
| 3 | HCP Terraform | **User token** (via `terraform login`, or `TF_TOKEN_app_terraform_io`) for your workstation | Local apply / teardown | `%APPDATA%\terraform.d\credentials.tfrc.json` (written by `terraform login`) |
| 4 | HCP Terraform | **Team token** for a team that can only access this workspace | `deploy-azure.yml` | GitHub secret `TF_API_TOKEN` |
| 5 | **Neon** | Account + **API key** (console, Account settings, API keys) | Terraform (Neon project, roles, databases); teardown | `NEON_API_KEY` env var; GitHub secret `NEON_API_KEY` |
| 6 | Neon | Organization id (`org-...`) from the organization settings, needed when your account uses organizations (Neon answers `org_id is required`); an account identifier, deliberately not committed | Terraform; teardown `-NeonOrgId` | `TF_VAR_neon_org_id`; GitHub variable `NEON_ORG_ID` |
| 7 | **Docker Hub** | Account (user or organization = image namespace) | Image hosting | `image_namespace` in `prod.tfvars`; GitHub variable `IMAGE_NAMESPACE` |
| 8 | Docker Hub | **Personal access token, Read & Write** | `ci.yml`, `release.yml` push images | GitHub secrets `DOCKERHUB_USERNAME`, `DOCKERHUB_TOKEN` |
| 9 | Docker Hub | **Read-only** access token (required: the apps always pull with credentials to avoid anonymous rate limits) | Container Apps pull; `deploy-azure.yml` image check | `dockerhub_token` (secrets file, see [Secrets and variables](#secrets-and-variables)); GitHub secret `DOCKERHUB_READ_TOKEN` |
| 10 | **SMTP provider** | Any SMTP relay: host, port (587 with STARTTLS), user name, password and a **verified sender address** | API emails (judge application decisions, entries, results) | `smtp_*` in `prod.tfvars`; password in the secrets file / GitHub secret `SMTP_PASSWORD` |
| 11 | **Microsoft Entra ID** | App registration `birrapoint-github-deploy` with a federated credential (OIDC, no password) | `deploy-azure.yml` logs in to Azure | GitHub secrets `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` |
| 12 | Microsoft Entra ID | *Recommended:* security group `birrapoint-terraform-operators` holding you and the deploy identity | Key Vault Secrets Officer for everyone who runs Terraform | `key_vault_secrets_officer_principal_ids` in `prod.tfvars` |
| 13 | **GitHub** | Repository admin; `azure-production` environment with required reviewers | `deploy-azure.yml` approval gate | Repository settings |
| 14 | **CloudAMQP** | Account + **customer API key** (<https://customer.cloudamqp.com/apikeys>) | Terraform (broker instance); teardown. See [Message broker](#message-broker) | `CLOUDAMQP_APIKEY` env var; GitHub secret `CLOUDAMQP_APIKEY` |

Terraform generates every other secret itself: the Keycloak admin password, the API admin-client
secret and the Neon role passwords. It stores them, and the broker address that CloudAMQP returns, in Key Vault and in
the HCP state.

**Neon plan.** The Free plan (100 CU-hours/month) suffices for low traffic or idle periods; use a paid
plan (Launch) before a live competition. See [Neon compute budget](#neon-compute-budget).

### Workstation tools

| Tool | Version | Needed for |
|---|---|---|
| Azure CLI (`az`) | current | Login, verification, teardown sweep |
| Terraform | 1.14.3 (same as `deploy-azure.yml`; `>= 1.9` works) | Apply / destroy |
| GitHub CLI (`gh`) | current | Secrets, variables, workflow runs |
| PowerShell 7 + Pester 5 | n/a | `infra/azure/scripts/teardown.ps1` and its tests (Windows PowerShell 5.1 ships Pester 3.4, which cannot run them) |

No local Docker is needed: images are built and published by GitHub Actions.

## Infrastructure state

State lives in **HCP Terraform**, which only stores it (execution mode **Local**: Terraform runs on your
workstation or the GitHub runner, never on HCP's servers).

- **One workspace per cloud and environment**, named `birrapoint-<cloud>-<env>` (R-109-09), so the Azure
  production workspace is `birrapoint-azure-prod`. It is selected with `TF_CLOUD_ORGANIZATION` and
  `TF_WORKSPACE` (environment variables locally, GitHub variables in CI). Terraform workspaces inside one root
  are not used (ADR-0046).
- **Create it**: sign up at <https://app.terraform.io>, create an organization (e.g. `birrapoint`), then a
  workspace of type **CLI-driven workflow**. Workspace, Settings, General, **Execution Mode: Local**, save.
  If it stays on Remote, the apply runs on HCP's servers, which have no Azure credentials, and fails.
- **Personal login versus team token.** On a workstation run `terraform login` (a user token stored in
  `credentials.tfrc.json`) or set `TF_TOKEN_app_terraform_io`. `deploy-azure.yml` uses a **team token** in the
  `TF_API_TOKEN` secret: in HCP Terraform, organization Settings, Teams, create a team (e.g. `github-deploy`)
  with access to this workspace only, then create its team token. Team management may need a paid HCP plan;
  on the free plan fall back to an organization or user token and mind the warning below.
- **Environment guard.** The workspace (`TF_WORKSPACE`) must hold the environment you deploy or tear down.
  `deploy-azure.yml` and `teardown.ps1` read `terraform output -raw environment` after `init` and stop when it
  differs from `BIRRAPOINT_ENVIRONMENT` (an empty state is allowed).
- **The state holds secrets.** It contains every generated production secret in plain text. Anyone with access
  to the workspace or a token for it can read them: scope the CI token to this workspace only, and never commit
  any secret.

## Secrets and variables

Non-secret inputs and secrets are kept apart.

| Where | What | In git |
|---|---|---|
| `infra/azure/environments/<env>/<env>.tfvars` | Every non-secret input: `environment`, `location`, `image_namespace`, `smtp_host`, `smtp_port`, `smtp_username`, `smtp_use_starttls`, `smtp_from_address`, Neon and sizing settings, `key_vault_secrets_officer_principal_ids`, optional `key_vault_name`, `messaging_transport`, `cloudamqp_plan`, `cloudamqp_region`, `messaging_poll_interval`, `messaging_outbox_query_delay`, `messaging_maintenance_interval` | yes; shared by a local apply and `deploy-azure.yml` |
| `infra/azure/environments/<env>/terraform.tfvars` | **Secrets only**: `smtp_password`, `dockerhub_username`, `dockerhub_token`; optional `stripe_secret_key`, `stripe_webhook_secret` | no (git-ignored, loaded automatically) |
| `TF_VAR_<name>` environment variables | The same secrets, instead of the file; also `TF_VAR_neon_org_id` | no |
| Environment variables | `NEON_API_KEY` and `CLOUDAMQP_APIKEY` (never in a file), `ARM_SUBSCRIPTION_ID`, `TF_CLOUD_ORGANIZATION`, `TF_WORKSPACE` | no |

Create the git-ignored file next to `prod.tfvars`:

```hcl
# infra/azure/environments/prod/terraform.tfvars  (never commit)
smtp_password = "<smtp password>"

# Required: the apps always pull images with Docker Hub credentials (anonymous pulls hit rate limits).
# Empty or blank values fail variable validation.
dockerhub_username = "<docker hub user>"
dockerhub_token    = "<read-only access token>"
```

or export `TF_VAR_smtp_password`, `TF_VAR_dockerhub_username` and `TF_VAR_dockerhub_token`. The Docker Hub
credentials are stored as Container App secrets.

Set `image_namespace` and the `smtp_*` placeholders in `prod.tfvars` before the first deploy
(`CHANGE-ME` is rejected by a validation), and commit the file through a PR:

```hcl
image_namespace   = "<docker hub user or org>"
smtp_host         = "<smtp host>"
smtp_port         = 587
smtp_username     = "<smtp user>"
smtp_from_address = "<verified sender>"
key_vault_secrets_officer_principal_ids = ["<object id of the Entra group from item 12>"]
```

The Entra group (item 12) matters as soon as two identities run Terraform: you locally and the CI identity.
Each apply grants Secrets Officer only to the identity running it plus this list, so without the group the CI
apply drops your access, and your next local plan or teardown fails with `403 ForbiddenByRbac` (only identities
with Secrets Officer on the vault can refresh its secrets). Create the group and add yourself now, and the CI
identity in [Azure identity](#3-azure-identity-for-deploy-azureyml-oidc-no-stored-password):

```powershell
$groupId = az ad group create --display-name birrapoint-terraform-operators `
  --mail-nickname birrapoint-terraform-operators --query id --output tsv
az ad group member add --group $groupId --member-id (az ad signed-in-user show --query id --output tsv)
$groupId   # goes into key_vault_secrets_officer_principal_ids
```

### Payment secrets (optional)

Payments stay off without them: organizers cannot connect a Stripe account ("Cobros" says it is not
available). Payments have not been checked against real Stripe: try one with a test account before setting prices.

| Terraform variable | GitHub `azure-production` environment secret | Stored in Key Vault as |
|---|---|---|
| `stripe_secret_key` | `STRIPE_SECRET_KEY` | `Stripe--SecretKey` |
| `stripe_webhook_secret` | `STRIPE_WEBHOOK_SECRET` | `Stripe--WebhookSecret` |

- **Both or neither.** With only one, the plan fails and names the missing one.
- **Key prefixes.** `sk_live_` or `rk_live_` in production; `sk_test_` or `rk_test_` elsewhere; `whsec_`
  for the webhook secret. Any other prefix stops the API at startup.
- **Live keys only here.** The deployed API runs as `Production`, whatever the environment name, and does
  not start with a test key. Terraform does not check this. Live keys belong to this deployment only,
  never to a developer machine.
- **Same values everywhere.** A local apply reads `terraform.tfvars` or `TF_VAR_*`; `deploy-azure.yml` reads the
  GitHub secrets. An apply without the values deletes the stored secrets and turns payments off.
- **Set them** with `gh secret set STRIPE_SECRET_KEY --env azure-production` and
  `gh secret set STRIPE_WEBHOOK_SECRET --env azure-production` (values prompted).

**Stripe setup, once** (platform account, live mode):

1. Enable Connect on the platform account.
2. Create a webhook endpoint (event destination):

   | Setting | Value |
   |---|---|
   | Address | `https://<web host>/api/v1/webhooks/stripe` (host of the `web_url` output; the web nginx proxies `/api`) |
   | Events from | Connected accounts |
   | Payload style | Snapshot |
   | Events | `checkout.session.completed`, `checkout.session.expired`, `account.updated` |

3. Its signing secret is `stripe_webhook_secret`.

An endpoint created with only `account.updated` needs the two `checkout.session.*` events added. Without them
payments expire although the brewer was charged, and nobody is told.

**Turn on, rotate or turn off** (to turn off, delete both values and skip steps 1, 5 and 6):

1. Create the key or signing secret in the Stripe Dashboard.
2. Update the GitHub secret, and `terraform.tfvars` or `TF_VAR_*` for local applies.
3. Apply (`gh workflow run deploy-azure.yml -f version=X.Y.Z`).
4. Restart the API, which reads secrets once at startup: `az containerapp revision restart -g <resource group> -n <api app> --revision <latest revision>`.
5. Check the API log for `Payments mode: Stripe`. If it says `Payments mode: Disabled` although the
   secrets are stored, restart the API again: an optional secret is skipped when the store
   answers with an error, for example while a new role assignment propagates.
6. When rotating, revoke the old value in Stripe.

### Return a payment by hand

BirraPoint never refunds. When a charge cannot register its beers, the organizer gets the email "Tienes que
devolver un pago" with the competition, brewer, beers, amount and the charge reference (`pi_...`).

1. The organizer signs in to their own Stripe Dashboard (the connected account that was charged, not the platform).
2. Search the `pi_...` reference among the payments.
3. Refund the full amount.

The payment stays `RefundDue` in BirraPoint afterwards. A paid beer that the brewer withdraws is refunded the same
way only if the organizer decides so; no email is sent for it. A notification that does not match its payment
(account, amount or currency) changes nothing: look for `A payment notification does not match` in the API log.

## Message broker

Integration events and background work travel through a managed RabbitMQ on [CloudAMQP](https://www.cloudamqp.com/)
by default, or through the database (ADR-0059). The AWS differences are in [`aws.md`](aws.md#message-broker).

| Terraform variable (`<env>.tfvars`) | Default | Meaning |
|---|---|---|
| `messaging_transport` | `RabbitMq` | `RabbitMq` or `Postgres`, passed to the API as `Messaging__Transport__Type` |
| `cloudamqp_plan` | `lemur` (free) | Only RabbitMQ plans are accepted |
| `cloudamqp_region` | `amazon-web-services::eu-west-1` | `<provider>::<region>` of the broker, next to `location` |

**Account and key.** Create the CloudAMQP account and a **customer API key** at
<https://customer.cloudamqp.com/apikeys>. Set it as `CLOUDAMQP_APIKEY`: an environment variable for local Terraform and
for the teardown, a GitHub secret for the deploy workflow. One account can serve both clouds.

**What Terraform creates.** One instance per deployment, `birrapoint-<env>-amqp` (output `cloudamqp_instance_id`,
module `infra/shared/modules/cloudamqp`), and the Key Vault secret `ConnectionStrings--rabbitmq` with its address,
read only by the API through Dapr. The address is also in the HCP state. The instance exists with
`messaging_transport = "Postgres"` too, so going back never deletes waiting messages. The application declares its own
queues and exchanges. The API image must come from a release that loads that secret.

### Limits and plan

The free plan (Little Lemur, `lemur`) costs nothing ([plans](https://www.cloudamqp.com/plans.html)):

| Limit | Free plan | What happens |
|---|---|---|
| Operations a month | 1,000,000 (a send and a receive count one each) | The provider blocks the broker until the 1st: see [When the monthly operations run out](#when-the-monthly-operations-run-out) |
| Queues | 100 | BirraPoint uses 43 at most |
| Connections | 20 | About 2, 4 while two revisions overlap |
| Waiting messages | 10,000 | |
| Unused queue | Expires after 28 days | Error queues included: see [Failed messages](#failed-messages) |
| Instance without traffic | Deleted after 2 months | Run `terraform apply` again, then restart the API |

To change the plan, set `cloudamqp_plan`, merge and apply. A change of `cloudamqp_region`, or between a shared
(`lemur`, `tiger`) and a dedicated plan, **replaces the instance and loses the waiting messages**: first wait until the
broker queues are empty, outside a live competition. The API reads the address once at startup, so restart its revision
after a replacement (`az containerapp revision restart`).

### When the monthly operations run out

New messages wait in the database outbox and nothing is lost there. The messages already in the broker cannot be read
or drained while it is blocked. Options, best first:

1. Change to `cloudamqp_plan = "tiger"` (paid): it is also a shared plan, so the instance should stay with its messages.
   Untested: apply only if the Terraform plan says `update in-place`. A dedicated plan replaces the instance and loses
   them.
2. Wait until the 1st, if no competition needs its results or emails before.
3. [Go back to the database transport](#go-back-to-the-database-transport) without emptying the queues. What the outbox
   holds is sent through the database. What is in the broker stays there and is handled only when the same instance is
   used again (`messaging_transport = "RabbitMq"`), and a queue left unused expires after 28 days.

### First apply

The behaviour of the real provider is **untested**: certificate, region and queue expiry.

1. Confirm that the region offers shared plans (`has_shared_plans`) before using `lemur` or `tiger`. The key is the
   password of an empty user (in Windows PowerShell use `curl.exe` and `$env:CLOUDAMQP_APIKEY`):

   ```bash
   curl -u ":$CLOUDAMQP_APIKEY" "https://customer.cloudamqp.com/api/regions?provider=amazon-web-services"
   ```

2. After the apply, check the API log for broker connection or certificate errors, and that the queues appear in the
   RabbitMQ console (CloudAMQP console, the instance, **RabbitMQ Manager**).
3. Finalize a test competition and check that its emails arrive.

### Change a running deployment from the database transport

Human steps. They apply to the first deploy with `messaging_transport = "RabbitMq"` on a deployment that already runs,
which is the default. To keep the database transport, set `"Postgres"` before that deploy (`CLOUDAMQP_APIKEY` is still
needed).

The old and the new version must not run together (ADR-0059): on Azure the old revision keeps working until the new one
is ready, so stop it before applying.

1. Choose a quiet time, outside a live competition. The API is down from step 3 until the new revision is ready.
2. Check what waits in the database transport (Neon console, SQL editor, database `birrapoint`). Expect no rows:

   ```sql
   SELECT q.name, count(*) FROM transport.message_delivery d
   JOIN transport.queue q ON q.id = d.queue_id
   WHERE q.type = 1 GROUP BY q.name;
   ```

   `type = 1` leaves out error and skipped queues. Delayed messages count, and can wait up to 1 hour. A queue of a
   reaction that no longer exists (for example `UpdateBosFlagsOnTableJudgesChanged`) never drains and does not block.
3. Stop the old version:

   ```powershell
   az containerapp revision list -n birrapoint-prod-api -g birrapoint-prod-rg --query "[?properties.active].name" -o tsv
   az containerapp revision deactivate -n birrapoint-prod-api -g birrapoint-prod-rg --revision <name>
   az containerapp replica list -n birrapoint-prod-api -g birrapoint-prod-rg --revision <name> -o table
   ```

   Deactivating a revision stops its replicas, but this is **not tested here** on an app in Single revision mode: do
   not continue until no replica runs.
4. Run the query of step 2 again. If messages wait, reactivate the revision
   (`az containerapp revision activate`, same arguments), wait and start over.
5. Deploy (`gh workflow run deploy-azure.yml -f version=X.Y.Z`, or a local `terraform apply`).
6. Check the API log and the RabbitMQ console.

If messages still wait, the new version refuses to start on RabbitMQ (FR-398): the log says how many and in which
queues, and nothing is lost. Apply with `messaging_transport = "Postgres"`, let them drain and start over. Work saved in
the outbox but not yet sent is redirected to the new transport at start, in both directions.

### Go back to the database transport

Nothing checks the broker at startup, so what is left there is never read.

1. In the RabbitMQ console, wait until every queue except `_error` and `_skipped` is empty, the `_delay_short` and
   `_delay_long` ones included (up to 1 hour).
2. Stop the old version (step 3 above) and check the queues again.
3. Set `messaging_transport = "Postgres"` in `prod.tfvars`, merge and apply.

The instance stays.

**Rolling back to a release from before the broker support.** It always uses the database and cannot send what the
outbox saved for RabbitMQ: one such row blocks the outbox. So first go back to `Postgres` on the current release, with
the steps above; its start redirects those rows. Deploy the older release only when the outbox is empty. Expect `0`:

```sql
SELECT count(*) FROM messaging."OutboxMessage";
```

### Failed messages

A message that fails every attempt stays in the `<queue>_error` queue of its reaction. Look at it in the RabbitMQ
console **before 28 days**, when an unused queue expires; nothing alerts. The failure is also in the API log (without
the message content), and that of a result email in the database: the competition's publish screen shows it and retries
it.

## Layout

The Terraform root of an environment is `infra/azure/environments/<env>` (providers, backend, variables, wiring
and its tests). It composes the modules `infra/azure/modules/{platform,key-vault,container-app}` and the modules
shared with AWS, `infra/shared/modules/{neon,cloudamqp}`. Teardown lives in `infra/azure/scripts` (ADR-0046).

**Adding an environment** (for example staging): copy `infra/azure/environments/prod` to
`infra/azure/environments/<env>`, rename `prod.tfvars` to `<env>.tfvars` and set its values, then create the HCP
workspace `birrapoint-azure-<env>` (Local mode). The CI discovery job finds the new root without a workflow edit.
Deploy it with `BIRRAPOINT_ENVIRONMENT=<env>` (and `-Environment` for the teardown).

## GitHub Actions setup

One-time configuration behind `deploy-azure.yml` (GitHub environment `azure-production`). Only this workflow
creates or changes Azure infrastructure in CI: it runs the same `terraform apply` as a workstation, so it can
also create a brand-new environment. Nothing here is stored in the repository. Commands are PowerShell, run from
the repository root, logged in with `az login` and `gh auth login`.

### 1. Docker Hub (CI, release and deploy)

Shared by both clouds: follow [`ci-setup.md` §1](ci-setup.md#1-docker-hub-ci-release-and-deploys).
`DOCKERHUB_READ_TOKEN` (required, read-only) is read by `deploy-azure.yml`, which fails early without it. The Docker Hub secrets
(`DOCKERHUB_USERNAME`, `DOCKERHUB_READ_TOKEN`) must be repository secrets, not environment-scoped: the early check runs in
the `resolve` job, which has no environment.

### 2. HCP Terraform, Neon, CloudAMQP and SMTP

Create the workspace and tokens as in [Infrastructure state](#infrastructure-state), then store the settings.
Values marked secret go to the `azure-production` environment (step 4).

| Kind | Name | Value |
|---|---|---|
| env secret | `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` | From step 3 |
| env secret | `TF_API_TOKEN` | HCP Terraform team token |
| env secret | `NEON_API_KEY` | Neon API key |
| env secret | `CLOUDAMQP_APIKEY` | CloudAMQP customer API key |
| env secret | `SMTP_PASSWORD` | SMTP relay password |
| env secret (optional) | `STRIPE_SECRET_KEY`, `STRIPE_WEBHOOK_SECRET` | [Payment secrets](#payment-secrets-optional), both or neither |
| secret (repository) | `DOCKERHUB_USERNAME` | Docker Hub user (already set for `ci.yml`) |
| secret (repository) | `DOCKERHUB_READ_TOKEN` | Read-only Docker Hub token |
| variable | `TF_CLOUD_ORGANIZATION`, `TF_WORKSPACE` | HCP organization and workspace |
| variable (optional) | `NEON_ORG_ID` | Neon organization id (not committed); needed when the account uses organizations (Neon answers `org_id is required`) |
| variable (optional) | `BIRRAPOINT_ENVIRONMENT` | Environment name, default `PROD`; selects `environments/<env>/<env>.tfvars` |

Non-secret inputs are **not** GitHub variables: they live in the committed `environments/<env>/<env>.tfvars`
(see [Secrets and variables](#secrets-and-variables)). `image_namespace` there is also what the Docker Hub
existence check in `deploy-azure.yml` uses. The HCP workspace must hold the same environment as
`BIRRAPOINT_ENVIRONMENT`; the workflow stops when it does not.

### 3. Azure identity for `deploy-azure.yml` (OIDC, no stored password)

The deploy identity runs the whole Terraform apply: it creates the resource group, Container Apps, Key Vault and
role assignments. It therefore needs **Contributor and User Access Administrator** (or RBAC Administrator) on the
subscription; a resource-group scope is not enough for a brand-new environment, because the group does not exist yet.

```powershell
$repo = "jesuscorral/birrapoint"
$sub  = az account show --query id --output tsv
$tenant = az account show --query tenantId --output tsv

# App registration + service principal
$appId = az ad app create --display-name "birrapoint-github-deploy" --query appId --output tsv
az ad sp create --id $appId | Out-Null

# Trust GitHub's OIDC token, but only for jobs running in the `azure-production` environment.
# Written without a BOM (Windows PowerShell 5.1's `Set-Content -Encoding utf8` adds one).
$federated = @{
  name      = "github-azure-production"
  issuer    = "https://token.actions.githubusercontent.com"
  subject   = "repo:${repo}:environment:azure-production"
  audiences = @("api://AzureADTokenExchange")
} | ConvertTo-Json
[IO.File]::WriteAllText("$PWD\federated.json", $federated, (New-Object Text.UTF8Encoding $false))
az ad app federated-credential create --id $appId --parameters "@federated.json"
Remove-Item federated.json

# Using the object id avoids a Graph lookup that can fail while the new service principal is
# still replicating.
$spObjectId = az ad sp show --id $appId --query id --output tsv
foreach ($role in "Contributor", "User Access Administrator") {
  az role assignment create --assignee-object-id $spObjectId --assignee-principal-type ServicePrincipal `
    --role $role --scope "/subscriptions/$sub"
}
```

Add this identity to the operators group so the CI apply does not lock you out of the vault:

```powershell
az ad group member add --group <group id> --member-id $spObjectId
```

The OIDC subject names the environment, not a branch. The environment's main-only branch policy in step 4 is what
ties this identity to `main`. It is mandatory, and more so because the identity is broad.

### 4. GitHub `azure-production` environment

```powershell
# Create the environment, restricted to deployments from main (MANDATORY: see step 3)
@{ deployment_branch_policy = @{ protected_branches = $false; custom_branch_policies = $true } } |
  ConvertTo-Json | gh api --method PUT "repos/$repo/environments/azure-production" --input - | Out-Null
gh api --method POST "repos/$repo/environments/azure-production/deployment-branch-policies" `
  -f name=main -f type=branch | Out-Null

# Azure identity, as environment secrets (only jobs in `azure-production` can read them)
gh secret set AZURE_CLIENT_ID       --env azure-production --body $appId
gh secret set AZURE_TENANT_ID       --env azure-production --body $tenant
gh secret set AZURE_SUBSCRIPTION_ID --env azure-production --body $sub

# Terraform inputs from step 2 (values prompted)
gh secret set TF_API_TOKEN  --env azure-production
gh secret set NEON_API_KEY  --env azure-production
gh secret set CLOUDAMQP_APIKEY --env azure-production
gh secret set SMTP_PASSWORD --env azure-production
gh variable set TF_CLOUD_ORGANIZATION --body "<org>"
gh variable set TF_WORKSPACE          --body "birrapoint-azure-prod"
```

Then add **required reviewers** in Settings, Environments, `azure-production`, Required reviewers. With reviewers
set, every deploy waits for an approval after its inputs (and the existence of the release images) have been
validated. Check that *Deployment branches and tags* shows only `main`. `deploy-azure.yml` also refuses to run
from any other branch. If you deploy an environment other than `PROD`, set it for the workflow too:
`gh variable set BIRRAPOINT_ENVIRONMENT --body "<environment>"`.

### 5. The release bot and `main`

Shared by both clouds: see [`ci-setup.md` §2](ci-setup.md#2-the-release-bot-and-main).

## Deploy

### Phase A: first deploy from the workstation

**A1. Publish the images.** `deploy-azure.yml` and Terraform only pull images; they never build them.

1. Create the Docker Hub token (item 8) and store it in GitHub:

   ```powershell
   gh secret set DOCKERHUB_USERNAME --body "<docker hub user>"
   gh secret set DOCKERHUB_TOKEN                 # paste when prompted
   gh variable set IMAGE_NAMESPACE --body "<docker hub user or org>"
   ```

2. Merge to `main`. `ci.yml` pushes `<ns>/birrapoint-{api,web,keycloak}:latest`.
3. Cut a release: `gh workflow run release.yml -f ref=main -f bump=patch`. This pushes
   `<ns>/birrapoint-*-release:X.Y.Z`. Note the `X.Y.Z` from the GitHub Release.

**A2. Workspace, Neon, CloudAMQP, SMTP, variables.** Create the HCP workspace ([Infrastructure state](#infrastructure-state)),
the Neon API key and organization id, the [CloudAMQP key](#message-broker) and the SMTP values; fill `prod.tfvars` and the secrets file
([Secrets and variables](#secrets-and-variables)).

**A3. Apply.**

```powershell
az login
az account set --subscription "<subscription id>"
terraform login                                   # stores the HCP user token

$env:TF_CLOUD_ORGANIZATION = "<org>"
$env:TF_WORKSPACE          = "birrapoint-azure-prod"
$env:ARM_SUBSCRIPTION_ID   = "<subscription id>"
$env:NEON_API_KEY          = "<neon api key>"
$env:CLOUDAMQP_APIKEY      = "<cloudamqp api key>"
$env:TF_VAR_neon_org_id    = "org-..."            # Neon organization (organization settings)

terraform -chdir=infra/azure/environments/prod init
# PowerShell splits an unquoted -var-file=...tfvars at the dot: keep the quotes.
terraform -chdir=infra/azure/environments/prod plan  "-var-file=prod.tfvars" "-var=release_version=X.Y.Z"
terraform -chdir=infra/azure/environments/prod apply "-var-file=prod.tfvars" "-var=release_version=X.Y.Z"
```

Bash equivalents (other versions shown):

```bash
az login && terraform login
export TF_CLOUD_ORGANIZATION=<org> TF_WORKSPACE=birrapoint-azure-prod NEON_API_KEY=<key> CLOUDAMQP_APIKEY=<key>
terraform -chdir=infra/azure/environments/prod init
terraform -chdir=infra/azure/environments/prod apply -var-file=prod.tfvars -var release_version=0.3.1
terraform -chdir=infra/azure/environments/prod apply -var-file=prod.tfvars -var release_version=0.3.1 -var keycloak_version=0.3.0
terraform -chdir=infra/azure/environments/prod apply -var-file=prod.tfvars -var release_version=latest   # CI images
terraform -chdir=infra/azure/environments/prod plan  -var-file=prod.tfvars -var release_version=0.3.1    # preview
```

`release_version` has no default (it must be explicit, so an apply never rolls to `latest` by accident); each
component's image is chosen independently: `api_version`, `web_version`, `keycloak_version` override it. `X.Y.Z`
deploys `<ns>/birrapoint-<component>-release:X.Y.Z`, `latest` deploys `<ns>/birrapoint-<component>:latest`.

Terraform owns the running image (ADR-0022): changing a version and applying creates a new revision of that app;
rollback is an apply with the previous version. **`latest` on an existing environment does not re-pull**, because
the template does not change; use release versions to update. The API migrates the database on startup. A local
apply has no revision health gate; `deploy-azure.yml` adds one after its apply (`.github/scripts/wait-revisions.sh`),
so check the revisions yourself (`az containerapp revision list`) after a local rollout.

On a first apply Terraform waits ~90 s after granting `Key Vault Secrets Officer`, for the role to reach the
vault, before writing the secrets. The apps' own role assignments can only be created once the apps (and so their
identities) exist, so a brand-new app's first revision may start before it can read its secrets. Terraform then
waits another ~120 s for those roles to propagate. The API retries refused reads for ~2.5 min and Keycloak's
loader for 180 s. A brand-new environment's first apply therefore takes several minutes longer. First start also
takes a few minutes: Keycloak creates its schema on Neon and imports the realm, and the API applies EF Core
migrations (including the BJCP catalog seed) before serving.

Outputs: `web_url`, `keycloak_url`, plus `environment`, `neon_project_id` and `cloudamqp_instance_id`.

**A4. Verify.**

```powershell
terraform -chdir=infra/azure/environments/prod output web_url
terraform -chdir=infra/azure/environments/prod output keycloak_url
terraform -chdir=infra/azure/environments/prod output -raw keycloak_admin_password   # Keycloak admin, user "admin"
az containerapp revision list -g birrapoint-prod-rg -n birrapoint-prod-api -o table   # repeat for -web, -kc
```

1. Open `web_url` and create an organizer with the welcome page's "Crear cuenta de organizador" button (no seeded
   account exists in production: the image strips the local-dev `organizer`/`organizer` user; registering from the
   plain sign-in screen grants no role). Then publish a competition, apply as a judge and accept the application
   to check the API's SMTP.
2. Replace the temporary bootstrap Keycloak admin with a permanent one and delete it. The production image has no
   admin console (Admin REST API only): follow [`keycloak-admin.md`](keycloak-admin.md).
3. Check that `verifyEmail` works: the self-registration in step 1 must send a verification e-mail (the production
   realm requires SMTP, see the same page).
4. Check the client address behind the proxies (below).

### Check the client address behind the proxies

Run after the first deploy and after any change to the proxy chain (ADR-0053). The anonymous rate limit (120
requests per minute) is per visitor address, which the API reads `ForwardedHeaders__ClientIpHops = 3` entries deep
in `X-Forwarded-For`: web external ingress, nginx, API internal ingress. **That number is deduced from
documentation and unverified until both checks pass**, in particular that the internal ingress also appends.

Both checks use `web_url`. Wait a minute between them.

**(a) Separate quotas.** On one network, keep this running until it prints `429`:

```bash
WEB=<web_url>
while true; do curl -s -o /dev/null -w '%{http_code}\n' "$WEB/api/v1/public/competitions"; done
```

While it still prints `429`, open `<web_url>/api/v1/public/competitions` from a different network (for example a
phone on mobile data). Expected: the list. A `429` there means everybody shares one quota: the chain has one hop
more than configured. Stop the loop with Ctrl+C.

**(b) A forged header does not reset the quota.** From one network, in under a minute:

```bash
for i in $(seq 1 250); do
  curl -s -o /dev/null -w '%{http_code}\n' -H "X-Forwarded-For: 203.0.113.$i" "$WEB/api/v1/public/competitions"
done | sort | uniq -c
```

Expected: some `429`. Only `200` means the forged value is taken as the address, so the limit can be dodged: the
chain has one hop fewer than configured.

If either check fails, change `ForwardedHeaders__ClientIpHops` in `infra/azure/environments/<env>/main.tf` (and
its plan test), apply, and run both again.

Even with the right number, a workload inside the Container Apps environment that calls the API without going
through nginx can choose its own address. Deploy only trusted apps in that environment.

### Phase B: later deploys through GitHub Actions

Prepare once: the Azure identity (step 3 above), the HCP team token ([Infrastructure state](#infrastructure-state)),
and the `azure-production` environment with secrets, variables, required reviewers and `main`-only branches (step 4).

```powershell
gh workflow run release.yml -f ref=main -f bump=patch      # new X.Y.Z (advances version.txt by a patch); ref may be a hotfix branch
gh workflow run deploy-azure.yml -f version=X.Y.Z                 # approve in the Actions tab
gh workflow run deploy-azure.yml -f version=X.Y.Z -f keycloak_version=X.Y.W   # per-component override / rollback
```

The workflow validates the version and checks that the images exist on Docker Hub. It waits for approval, then
guards that the HCP workspace holds the same environment. It then applies and waits for every Container App
revision to become healthy. Rollback is an apply of the previous version.

#### Rolling back past a schema-contracting migration

The API migrates on start, but redeploying an older image never runs a migration's `Down`. If the release you roll
back past drops columns the older image still writes, roll the schema back first, against the Neon **direct**
(non-pooled) connection string, then redeploy the older version:

```powershell
# One migration history per context: run it for each context whose schema changed.
# Module contexts (Catalog, Organization, Judging, Publication):
dotnet ef database update <last migration of the target release> --project src/Modules/BirraPoint.<Module> --startup-project src/BirraPoint.Host --context <Module>DbContext --connection "<Neon direct connection string>"
# Messaging and Audit contexts (shared kernel):
dotnet ef database update <last migration of the target release> --project src/BirraPoint.Common --startup-project src/BirraPoint.Host --context <Messaging|Audit>DbContext --connection "<Neon direct connection string>"
```

Known case: `DropAuditLogTimestamps` (ADR-0035) drops `AuditLogs.CreatedAt`/`UpdatedAt`. To go back to a release
before it, run the command with `AddDispatchJobLease`; otherwise every audited command of the older image fails.
Deploy that release outside a live competition: while the new revision starts and migrates, the old one cannot
record audit rows.

#### After a migration-baseline change

ADR-0043 gave every module its own migration history. `LegacyDatabaseGuard` refuses to start the API on a database
built from an older baseline and logs `The database was built from a previous migration baseline (...)`. The
Container App revision then fails its probes and never turns healthy. The local fix (the Aspire "Reset database"
command, ADR-0041) does not exist in the cloud, so a human resets the database, **losing all application data**
(take a Neon branch or backup first if you need it):

1. Neon console, the project, **Databases**: drop and recreate the `birrapoint` database with the same owner role.
   Keep `keycloak` (users and realm live there; Terraform owns it).
2. Restart the API: **Container Apps, the API app, Revisions, Restart** (or redeploy). Startup migrations then
   build every context from its own baseline.

The `birrapoint` database and role come from the `branch` block of `neon_project.main`; recreating the database with
the same name and owner role leaves the Terraform state without drift, so no `terraform apply` is needed.

### Tests

`terraform -chdir=infra/azure/environments/prod test` (mocked providers, no credentials; every module under
`infra/azure/modules/*` has its own suite) covers image resolution, version validation, naming and the absence of a
deploy-client secret. Teardown logic is covered by Pester (`infra/azure/scripts/tests`, Pester 5+):

```powershell
Install-Module Pester -MinimumVersion 5.0 -Scope CurrentUser -SkipPublisherCheck   # once
Invoke-Pester infra/azure/scripts/tests
```

Both run in `infra.yml` when `infra/**` changes.

## Operate and tear down

### Restore: Neon point-in-time recovery (FR-047)

There is no self-managed backup job. Neon keeps a write-ahead-log history for `neon_history_retention_seconds`
(default 21600 s = 6 hours, the free-plan maximum; raise it on a paid plan) and can restore any moment inside that
window:

1. Neon console, project `birrapoint-prod-neon` (id: `terraform output neon_project_id`), **Restore**.
2. Pick branch `main` and the timestamp to restore to, then confirm. Neon keeps a backup branch of the pre-restore
   state, so the restore itself is reversible.
3. Both databases (`birrapoint` and `keycloak`) live on that branch and are restored together, which keeps
   application data and Keycloak user ids consistent.
4. Restart the API and Keycloak revisions so they drop pooled connections: `az containerapp revision restart` for
   `birrapoint-prod-api` and `birrapoint-prod-kc`.

PITR only works while the Neon project exists: `teardown.ps1` deletes it, so nothing can be restored afterwards.
For a non-destructive check first, create a branch from a past timestamp (Neon console, Branches, New branch,
"Past data") and inspect it with `psql` before restoring `main`. Delete it afterwards.

### Erased personal data and backups (ADR-0058)

Data that a person erased stays in the recovery history for `neon_history_retention_seconds` (default 6 hours). A
**branch or dump keeps it until you delete it**, including the pre-restore branch that a restore creates. Logs, sent
emails, the email provider and Stripe keep their own records.

#### Error queues from before erasures existed

Until the version that brought "Borrar mis datos", a failed email could leave the address of its recipient in the error
queues. Once, after deploying it, look at what is there and delete it (database `birrapoint`). Those messages were
already given up; nothing processes them.

```sql
SELECT q.name, count(*) FROM transport.queue q JOIN transport.message_delivery d ON d.queue_id = q.id
WHERE q.type = 2 GROUP BY 1;

DELETE FROM transport.message m USING transport.message_delivery d, transport.queue q
WHERE q.type = 2 AND d.queue_id = q.id AND d.transport_message_id = m.transport_message_id;
```

#### Erasures after a restore

A restore undoes every erasure made after the restore point `T`, Keycloak account included, and restores
`AccountErasures` to `T` too. Repeat them by hand right after restoring, using the pre-restore branch ("before") and
the restored `main` ("after"). Each branch has its own connection string in the Neon console.

1. On "before", database `birrapoint`, count what has to be repeated (use `T` in UTC):

   ```sql
   SELECT "ErasedAt", "KeepsAccount" FROM organization."AccountErasures" WHERE "ErasedAt" > 'T' ORDER BY 1;
   ```

   No rows: go to step 4.
2. Find the accounts. Save each query below with `psql -At -c "<query>"`, once per branch, sorted (`| sort`). The
   lines that are only in "after" (`comm -23 after.txt before.txt`) are the candidates of both lists.
   - Deleted accounts, database `keycloak`:

     ```sql
     SELECT u.id FROM user_entity u JOIN realm r ON r.id = u.realm_id WHERE r.name = 'birrapoint';
     ```

   - People whose data was anonymised or deleted, organizers included, database `birrapoint`:

     ```sql
     SELECT "KeycloakUserId" FROM organization."Participants"
     UNION SELECT "KeycloakUserId" FROM organization."JudgeApplications"
     UNION SELECT "KeycloakUserId" FROM organization."JudgeProfiles"
     UNION SELECT "KeycloakUserId" FROM organization."BrewerProfiles";
     ```

   Check the result against step 1: an account that somebody deleted by hand in Keycloak shows up too.
3. For each account, set a password in the Keycloak admin console ([`keycloak-admin.md`](keycloak-admin.md), Users,
   Credentials), sign in to the app as that user in a private window, and use "Ajustes" → "Borrar mis datos". This runs
   the whole erasure again, result sheets and account included. If a competition refuses it, repeat when it finishes.
4. Delete the pre-restore branch, and any other branch or dump taken for the restore. This also gives up undoing it.

### Tear down (wipes everything, data included)

```powershell
$env:NEON_API_KEY = "<key>"   # plus TF_CLOUD_ORGANIZATION, TF_WORKSPACE, terraform login, az login
$env:CLOUDAMQP_APIKEY = "<key>"
./infra/azure/scripts/teardown.ps1 -WhatIf  # preview, changes nothing
./infra/azure/scripts/teardown.ps1          # wipes everything; asks to type the resource group name (-Force skips it)
```

Always a full wipe, **data included**; the next deploy starts from scratch (ADR-0022):

1. `terraform init` against the HCP workspace and the environment guard (the workspace must hold the requested
   environment or be empty, otherwise nothing is changed), then, after the confirmation, `terraform destroy` of
   everything Terraform manages: Container Apps, environment, Log Analytics, Key Vault (purged), role assignments,
   the Neon project and the CloudAMQP instance;
2. a sweep of whatever remains, found by name: Log Analytics purge and `az group delete` of `birrapoint-<env>-rg`,
   purge of the soft-deleted Key Vault, deletion of the Neon project whose id is in the Terraform state
   (`terraform output neon_project_id`), after the Neon API confirms its name is exactly `birrapoint-<env>-neon`.
   Neon is never selected by name alone, because the account is shared with the AWS deployment
   (`birrapoint-<env>-aws-neon`): with an empty state the script only reports name matches, and
   `-NeonProjectId <id>` deletes one (its name must still match). The CloudAMQP instance `birrapoint-<env>-amqp`
   follows the same rules, with the id of output `cloudamqp_instance_id` or `-CloudAmqpInstanceId <id>` (the account is
   shared too). Only the instance list is read, because the details of one instance include its password;
3. removal of the local `infra/azure/environments/prod/.terraform` and a final verification.

Pass `-Environment` for an environment other than `PROD` (its `environments/<env>/<env>.tfvars` is used),
`-NeonOrgId` for the Neon organization (default: `TF_VAR_neon_org_id`, then the API key's only organization).
Accounts, tokens, Docker Hub images, GitHub secrets and the HCP workspace itself are not touched, so the next
deploy is just step A3 (or Phase B) again. The script is idempotent: re-run it after a partial failure. Log
Analytics and Key Vault are purged, not soft-deleted (`permanently_delete_on_destroy`,
`purge_soft_delete_on_destroy`), so a redeploy never collides with them (the vault's name is globally unique). The
same provider setting purges Log Analytics immediately if Terraform ever *replaces* the workspace during a normal
apply. The realm is imported on the first start of a brand-new environment with the right `SPA_URL`, so no Keycloak
client needs fixing after a redeploy.

### State from before ADR-0022

Environments deployed with `deploy.ps1` keep their state in an Azure Storage account
(`birrapoint-<env>-tfstate-rg`). Either remove them with the previous version of `teardown.ps1`
(`git show <old-commit>:infra/teardown.ps1`) and deploy fresh, or move the state with `terraform init -migrate-state`
after pointing a local `backend "azurerm"` block at it.

## Neon compute budget

Neon Free gives each project 100 CU-hours of compute per month (0.25 CU for about 400 h). When it is exhausted the
compute is **suspended until the next billing period or an upgrade** (data is kept, but the API and Keycloak cannot
reach the database). Free also fixes scale-to-zero at 5 minutes of inactivity (no active queries; idle connections
alone should not keep it awake, per Neon's docs - confirm in the console, Monitoring). Launch ($0.106/CU-hour) can
disable scale-to-zero and has no monthly cap. The project pins a 0.25 CU floor (`primary_compute` in
`infra/shared/modules/neon/main.tf`).

Wake sources, and what this deployment does about each:

| Source | Effect | Mitigation |
|---|---|---|
| Outbox delivery query; transport poll and maintenance (`Postgres` transport only) | the outbox, and the PostgreSQL transport, poll the database; short intervals keep compute on 24/7. Delivery latency does not depend on them (LISTEN/NOTIFY on the direct endpoint wakes the consumer) | `messaging_poll_interval`, `messaging_outbox_query_delay`, `messaging_maintenance_interval`, default `00:10:00` each |
| Keycloak cluster discovery (default `ispn` cache, JDBC_PING) | measured on Keycloak 26.2: a `SELECT ... FROM JGROUPS_PING` every 30-40 s; the longest quiet gap in 37 min was 65 s, so compute never suspends (24/7: about 182 CU-h/month, above the Free cap) | the image sets `KC_CACHE=local` (build and run time; `infra/keycloak/Dockerfile`). Single replica only: more than one needs `ispn` again |
| Keycloak pool validation (Quarkus Agroal default: idle connections validated every 2 min) | measured: `state_change` of every pooled connection moves every 2 min even with no queries logged, which alone keeps a 5 min suspend timer from firing | `infra/keycloak/quarkus.properties` (copied to `conf/quarkus.properties`): background validation off, validation on borrow for connections idle over 5 s, so the connection Neon closed on suspend is replaced instead of failing the first request (measured: without it, HTTP 500 after a server-side disconnect) |
| Keycloak housekeeping task (expired revoked tokens, events, sessions; default every 900 s) | measured every 15 min; each run wakes compute for at least its 5 min suspend delay | `KC_SPI_SCHEDULED_INTERVAL=21600` (6 h; seconds). Works in 26.2 (debug log shows the interval) but is not listed by `kc.sh start --help-all`; re-check on a Keycloak upgrade |
| Keycloak health check | `/health/ready` validates the pooled DB connections on every call (measured, Keycloak 26.2: `/health/live` and `/health/started` do not touch the DB) | the ACA readiness probe uses `/health/live`; the lost signal is "database unreachable" in the probe (Keycloak still fails requests itself) |
| Real traffic (organizers, judges, offline sync) | active time during use | none; this is the point of the database |

Estimate with the defaults and an idle system, assuming each wake costs about 5.5 min of compute (the 5 min suspend
delay plus the work): 4 Keycloak housekeeping wakes a day is about 3 CU-h/month, the messaging polls (default 10 min) add
to it, so roughly 20 CU-h of the 100 free. Without the Keycloak settings above (image defaults) compute never
suspends: about 182 CU-h/month. Method: Keycloak 26.2 on Postgres 16 in Docker, idle, `pg_stat_activity` sampled
every 30 s plus `log_statement=all`; the Neon billing side (what counts as activity, per-wake cost) is not measured
here - confirm in the console, Monitoring, CU-hours. A busy event week uses more.

**Recommendation.** Free plan works for low traffic and idle periods with the default intervals. A paid plan (Launch) is a
**prerequisite for a live competition period** or any guaranteed availability: a suspended compute means no logins
and no evaluations until the next period. Check the Neon console, Monitoring, CU-hours, before an event.

### Legacy outbox drain before the release that drops it

Human step, once. The release that stopped writing to the old module outboxes (`organization."OutboxMessages"`,
`judging."OutboxMessages"`) still runs the legacy dispatcher to drain them. The next release adds the
`DropLegacyOutbox` migrations, which drop the old `OutboxMessages` and `InboxMessages` tables (Organization, Judging)
and `publication."InboxMessages"`.

1. With the drain release live, check each schema (`organization`, `judging`):
   `SELECT "Status", count(*) FROM organization."OutboxMessages" GROUP BY 1;`. Expect no `Pending` or `Delivering`.
2. Inspect any `Dead` row (type, last error, occurred at) and decide before deploying: `Dead` and `Delivered` rows are
   dropped with the tables.
3. Deploy the release with `DropLegacyOutbox` only after step 1 is clean. Migrations run at startup
   (`Database:MigrateOnStartup`). Before any context migrates, startup checks both old outboxes at once: if a row
   is still `Pending` or `Delivering` in either schema, it stops with an explicit message (FR-128) and migrates
   nothing, so no old table is dropped. The new revision does not start and the previous one keeps serving and
   draining. Wait for the drain and redeploy.
4. Then run the check below.

### Legacy job queue drain before the release that drops it

Human step, once (#151, ADR-0047). The release that removes the legacy job queue runs migration `DropLegacyJobs`
(Messaging context), which runs `DROP SCHEMA jobs CASCADE`. It refuses while `jobs."DispatchJobs"` has `Pending` or
`Running` rows, and a startup guard (`LegacyJobsDrainGuard`) stops the API before any context migrates, so nothing
is dropped and the previous revision keeps serving.

1. Deploy outside a live competition.
2. With the previous release live, check the queue is empty. Expect 0:
   `SELECT count(*) FROM jobs."DispatchJobs" WHERE "Status" IN ('Pending','Running');`
3. Deploy. If the guard stops startup, wait for the previous release to drain the rows and redeploy.
4. **Release order.** Deploy the results-pipeline release first and let it start once: its backfill migrations
   (`publication."ResultEmailDelivery"`, `publication."ResultsPipelines"`) read `jobs."DispatchJobs"`, which
   `DropLegacyJobs` removes (Messaging migrates before Organization and Publication). `LegacyJobsDrainGuard` refuses
   to start while the table exists and either backfill migration is missing from its context's history.
5. The two Publication integration-event consumers keep their receive-queue names
   (`StageGeneratePdfsOnCompetitionFinalized`, `StageRefreshOnEvaluationCorrected`). Do not delete those queues.

**Rolling back past this release.** The previous image starts: its Jobs context finds no history, so it
recreates an empty `jobs` schema, and its job worker polls every 30 s (`dispatch_poll_interval` is gone from
Terraform, so the code default applies), which keeps Neon compute awake while rolled back. Rolling forward again
does not re-run `DropLegacyJobs`; once the check above returns 0, drop the leftover schema by hand:
`DROP SCHEMA jobs CASCADE;`

### Judge applications: before and after the release that adds them

Human step, once. Migration `JudgeApplications` (Organization) allows one judge row per account and competition. When
an account holds two, only the row with the latest `UpdatedAt` keeps it. The other row stays without an account: the
judge no longer sees its tables. The queries below only read.

1. **Before**, list the duplicates. Expect no rows:

   ```sql
   SELECT c."Name", c."State", j."Id", j."Email", j."UpdatedAt",
          (SELECT count(*) FROM judging."TableJudges" t WHERE t."JudgeId" = j."Id" AND t."RemovedAt" IS NULL) AS seats,
          (SELECT count(*) FROM judging."Evaluations" e WHERE e."JudgeId" = j."Id") AS evaluations
   FROM organization."Judges" j
   JOIN organization."Competitions" c ON c."Id" = j."CompetitionId"
   WHERE (j."CompetitionId", j."KeycloakUserId") IN (
       SELECT "CompetitionId", "KeycloakUserId" FROM organization."Judges"
       WHERE "KeycloakUserId" IS NOT NULL
       GROUP BY 1, 2 HAVING count(*) > 1)
   ORDER BY c."Name", j."KeycloakUserId", j."UpdatedAt" DESC;
   ```

   The first row of each account is the one that keeps it. If it is not the one the judge is using (seats,
   evaluations), the organizer must resolve it before the deploy: in `Draft` or `Active`, seat the judge with the row
   that keeps the account. In `InEvaluation` seats cannot be moved, so do not deploy until that competition is
   `Finalized`.
2. **During** the deploy, do not edit tables or judges until the old revision has stopped. It can still process the
   removed `judging.table-judges-changed` event and clear a Best of Show mark.
3. **After**, check:

   - The API started and `organization."__EFMigrationsHistory"` lists `..._JudgeApplications`.
   - The query of step 1 returns no rows.
   - In a `Draft` or `Active` competition, the entries of its judges show the Best of Show mark, seated or not.
   - Messages of the removed `judging.table-judges-changed` event may stay unread in their old queue
     (`UpdateBosFlagsOnTableJudgesChanged`), which no longer has a consumer. This is harmless: the migration
     recalculated the flags. To count them:

     ```sql
     SELECT q.name, count(*) FROM transport.message_delivery d
     JOIN transport.queue q ON q.id = d.queue_id
     WHERE q.name LIKE 'UpdateBosFlagsOnTableJudgesChanged%' GROUP BY q.name;
     ```

### Judges without an account

Migration `RemoveJudgeProvisioning` (Organization, ADR-0055) refuses to run, and the API does not start, while a judge
has no account. This includes the duplicate rows that the `JudgeApplications` migration above leaves without one. The
application has no real data yet, so recreate the database instead of repairing rows. To check before a deploy (expect
`0`):

```sql
SELECT count(*) FROM organization."Judges" WHERE "KeycloakUserId" IS NULL;
```

### Neon checks for the PostgreSQL transport

Only for `messaging_transport = "Postgres"`. Human step, once, before the first deploy that runs that transport (it
keeps one `LISTEN` connection open). Run it after the legacy outboxes are drained and the legacy job queue is gone,
so no old poll masks the `LISTEN` effect. Variables (TimeSpan `hh:mm:ss`, `00:00:01` to `23:59:59`, default `00:10:00`):
`messaging_poll_interval` (`Messaging__Transport__PollingInterval`), `messaging_outbox_query_delay`
(`Messaging__Outbox__QueryDelay`) and `messaging_maintenance_interval`
(`Messaging__Transport__MaintenanceInterval`).

1. Idle `LISTEN` connection: with the API running and no traffic, check in the Neon console (Monitoring) that the
   compute still suspends after 5 minutes idle. If the single `LISTEN` connection keeps it awake, the Free budget no
   longer holds; use the [broker](#message-broker) instead.
2. Direct endpoint: `LISTEN`/`NOTIFY` does not work through the pooler (PgBouncer, transaction mode). The messaging
   transport reads `ConnectionStrings--dbDirect` (host without `-pooler`); EF traffic keeps using
   `ConnectionStrings--db`. Confirm the secret host has no `-pooler` suffix and that the app log shows no
   notification errors.
3. Transport objects: the transport creates schema `transport` and role `transport` at startup with the app's own
   database credentials. Confirm that user could create them (the API log shows no transport-infrastructure error).

## Troubleshooting and known limitations

- **`403 ForbiddenByRbac` on plan/apply/destroy**: your identity lost Key Vault Secrets Officer after another
  identity applied. Put an Entra group with every operator in `key_vault_secrets_officer_principal_ids`.
- **Apply runs on HCP and fails with no Azure credentials**: the workspace is on Remote. Set Execution Mode to Local.
- **`org_id is required` from Neon**: set `TF_VAR_neon_org_id` (or the `NEON_ORG_ID` variable in CI).
- **API revision never turns healthy with `The database was built from a previous migration baseline`**: see
  [After a migration-baseline change](#after-a-migration-baseline-change).
- Default `*.azurecontainerapps.io` host names; no custom domain yet.
- **Key Vault is reachable over its public endpoint** (Azure RBAC still required): the Container Apps environment
  has no virtual network, so there is no private endpoint yet.
- **Secrets are read once at startup**: a rotated secret reaches an app on its next revision or restart.
- **Realm changes after the first start are not applied.** `--import-realm` skips a realm that already exists, so
  rotating `random_password.api_admin_client_secret` or changing the web URL (e.g. a custom domain) does not reach
  Keycloak: update the client through the Admin REST API too ([`keycloak-admin.md`](keycloak-admin.md)), or role
  grants / login redirects break.
- **Revision rollout overlap.** Even in `Single` revision mode ACA briefly runs the old and the new API revision
  together, and both consume messages. Consumers are idempotent and the bus redelivers unacknowledged messages, so a message in
  flight is not lost; deploy outside a live competition. A change of transport also needs the old revision stopped
  ([Message broker](#change-a-running-deployment-from-the-database-transport)).
- **Keycloak hardening**: brute-force detection, password policy, `verifyEmail` (needs a working SMTP relay) and no
  admin console are baked into the image; details and the bootstrap-admin replacement in
  [`keycloak-admin.md`](keycloak-admin.md). The realm is imported once, so an existing environment keeps its old
  realm settings.
- **Docker Hub rate limits.** Anonymous pulls from ACA's shared outbound IPs can be throttled, so `dockerhub_username`
  + a read-only `dockerhub_token` are mandatory and always wired into the Container Apps registry configuration,
  public repositories included.
- **Neon compute.** With the defaults compute wakes about 30 times a day (see
  [Neon compute budget](#neon-compute-budget)); shorter messaging poll intervals, a second Keycloak replica or a
  changed Keycloak image setting can keep it awake around the clock, above the free plan's monthly allowance.
- **API health probes.** The API container has explicit startup, readiness and liveness HTTP probes on `/alive`
  (port 8080), which has no dependencies. Never probe `/health`: it includes a Postgres check and would keep the Neon
  compute awake 24/7 (ADR-0025); use it only for manual diagnostics (`curl https://<internal fqdn>/health` from
  inside the environment; it wakes Neon and answers 503 when the database is unreachable). ACA caps a probe's failure
  threshold at 10, so the startup budget is 10 x 25 s = 250 s (migrations on start plus Dapr secret retries, ~200 s
  worst case). Rollout semantics: before, ACA's default TCP probe only proved the port was open; now a revision whose
  app does not answer `/alive` stays unready, so `wait-revisions.sh` (latest revision == latest ready revision,
  healthy) fails the deploy instead of passing on an open port, and in Single revision mode traffic stays on the
  previous revision. A hung process is restarted by the liveness probe.
- **Telemetry today.** Console logs go to Log Analytics. The API exports OpenTelemetry (OTLP) only when
  `OTEL_EXPORTER_OTLP_ENDPOINT` is set; none is configured in the cloud, and no paid telemetry resource
  (Application Insights, managed collectors) is created. Validating logs and the probes in ACA is still pending.
- Keycloak's JDBC connection uses `sslmode=require` (encrypted, server certificate not verified); the API's Npgsql
  connections use `VerifyFull`.

## Checklist

- [ ] Azure subscription, Owner role
- [ ] HCP organization + workspace `birrapoint-azure-<env>` in **Local** mode; `terraform login` done
- [ ] Neon API key (+ org id if needed)
- [ ] CloudAMQP account + customer API key; region confirmed for the plan
- [ ] Docker Hub account + Read & Write token in GitHub; `IMAGE_NAMESPACE` variable
- [ ] `latest` images (merge to `main`) and a release `X.Y.Z` (`release.yml`)
- [ ] SMTP credentials + verified sender
- [ ] `prod.tfvars` filled and merged (`image_namespace`, `smtp_*`, operators group)
- [ ] Git-ignored `terraform.tfvars` (or `TF_VAR_*`) with `smtp_password`, `dockerhub_username`, `dockerhub_token`
- [ ] First local `init` + `apply`; app reachable, application decision email received
- [ ] Keycloak `admin` password changed
- [ ] Client-address check: both parts pass
- [ ] Entra app registration + federated credential + roles; added to operators group
- [ ] HCP team token
- [ ] GitHub `azure-production` environment: secrets, variables, reviewers, `main`-only
- [ ] `deploy-azure.yml` run end to end

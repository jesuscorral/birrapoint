# Deployment on AWS (Terraform → ECS Fargate + CloudFront + Neon + CloudAMQP)

Constitution v1.5.1, research R-17/R-18/R-19/R-21, ADR-0016/ADR-0021/ADR-0022/ADR-0023/ADR-0046, FR-043–FR-047, FR-064.

## Overview

This is the end-to-end guide to deploy BirraPoint to **AWS** (ECS Fargate, ALB, CloudFront, Secrets Manager, Neon, CloudAMQP)
from scratch, and to operate it afterwards (ADR-0022, ADR-0023). The Azure equivalent is [`azure.md`](azure.md). The
environment root `infra/aws/environments/prod` (composing `infra/aws/modules/*` and `infra/shared/modules/{neon,cloudamqp}`) is
independent of `infra/azure/environments/prod`: a deployment targets one cloud, with its own HCP Terraform workspace,
`<env>.tfvars`, GitHub environment, tests and teardown. Only the Docker Hub images, `infra/keycloak` and the Neon
and CloudAMQP accounts are shared. What both clouds share (Docker Hub, release bot, workflow overview) is in
[`ci-setup.md`](ci-setup.md).

There are two phases:

- **Phase A**: the first deploy, from your workstation with your own AWS credentials.
- **Phase B**: every later deploy, through `deploy-aws.yml` in GitHub Actions.

Both run the same `terraform apply` against the same HCP Terraform state, with the same committed
`infra/aws/environments/prod/prod.tfvars`.

### Topology

```text
                              Internet (https, *.cloudfront.net certificates)
               ┌───────────────────────┴────────────────────────┐
     ┌─────────▼──────────┐                           ┌─────────▼──────────┐
     │ CloudFront (web)   │                           │ CloudFront (kc)    │  caching disabled,
     │ birrapoint-prod-web│                           │ birrapoint-prod-kc │  WebSockets pass through
     └─────────┬──────────┘                           └─────────┬──────────┘
               │ http + X-Origin-Verify (secret) + Forwarded: proto=https
               └────────────────────────┬───────────────────────┘
                              ┌─────────▼──────────┐   security group: only the CloudFront
                              │ ALB  -prod-alb :80 │   origin-facing prefix list; default
                              │ default: fixed 403 │   action 403, forward only with the secret
                              └────┬──────────┬────┘   header (one value per distribution)
                       8080 (ALB)  │          │  8080 + 9000 health (ALB)
             ┌─────────────────────▼──┐   ┌───▼─────────────────────┐
             │ ECS service -prod-web  │   │ ECS service -prod-kc    │ Keycloak 26 + daprd
             │ nginx: PWA + /api,/hubs│   │ task role: own secrets  │──▶ Secrets Manager
             └───────────┬────────────┘   └───────────┬─────────────┘
          8080 (web SG)  │ api.birrapoint-prod.local  │ direct endpoint
             ┌───────────▼────────────┐               │
             │ ECS service -prod-api  │──▶ Secrets    │      ┌────────────────────────┐
             │ 1 task + daprd         │    Manager    └─────▶│ Neon project           │
             └───────────┬────────────┘                      │ prod-aws-neon          │
                         └─ pooled endpoint (migrations: direct) ▶ db birrapoint /     │
   birrapoint-prod-ecs cluster, birrapoint-prod-vpc: 2 public subnets,│ keycloak       │
   no NAT gateway; tasks get a public IP for egress only      └────────────────────────┘
   API ── amqps ──▶ birrapoint-prod-aws-amqp (CloudAMQP, outside AWS)
```

- **Naming** (ADR-0021): every resource is `birrapoint-<environment>-<acronym>`, the environment
  lower-cased (`environment`, default `PROD`): `-vpc`, `-alb`, `-ecs` cluster, `-api` / `-web` /
  `-kc` services, `-web` / `-kc` CloudFront comments, `-aws-neon` (the Neon account is shared with
  the Azure root, whose project is `-neon`: the AWS name differs so the two never collide), `-aws-amqp` CloudAMQP
  instance (same reason). Cloud Map namespace
  `birrapoint-<env>.local`, log groups `/birrapoint/<env>/<service>` (30 days).
- **Images** come from Docker Hub, never built by the deployment (`image_namespace`,
  `release_version`, `api_version`/`web_version`/`keycloak_version`; ADR-0022): `latest` →
  `<ns>/birrapoint-<c>:latest`, `X.Y.Z` → `<ns>/birrapoint-<c>-release:X.Y.Z`. Terraform owns the
  running image: changing the version and applying registers a new task definition and ECS rolls
  the service. `dockerhub_username` + `dockerhub_token` (read-only token) are mandatory, even for
  public repositories (anonymous pulls from ECS shared IPs hit Docker Hub rate limits); they
  go to a Secrets Manager secret read only by the task execution role (`repositoryCredentials`).
- **Network**: dedicated VPC `10.40.0.0/16`, 2 public subnets in 2 AZs, internet gateway, **no NAT**
  (about 32 USD/month saved per gateway). Tasks run with `assign_public_ip` only for egress
  (Docker Hub, Neon, SMTP, Secrets Manager). The security groups are the only inbound control:
  ALB ← CloudFront prefix list (tcp/80); web, Keycloak (8080, and 9000 for health) ← ALB;
  API (8080) ← web tasks only. The API has no load balancer and no public route.
- **HTTPS**: CloudFront terminates TLS on the free `*.cloudfront.net` certificate and reaches the
  ALB over HTTP. The ALB overwrites `X-Forwarded-Proto` with `http`, so each distribution adds the
  standard header `Forwarded: proto=https`; Keycloak runs with `KC_PROXY_HEADERS=forwarded` and
  `KC_HOSTNAME=<keycloak_url>`.
- **The API runs exactly one task** (`desired_count = 1`, deployment 0% min / 100% max, so the old
  task stops before the new one starts: a short API outage per deploy): SignalR has no backplane
  (messaging consumers are multi-replica safe, ADR-0047).
- **Service discovery**: Cloud Map private DNS (`api.birrapoint-<env>.local`), not ECS Service
  Connect: nginx resolves `API_UPSTREAM` per request with its `resolver` directive, which ignores
  the `/etc/hosts` entries Service Connect writes. The image derives `NGINX_LOCAL_RESOLVERS` from
  `/etc/resolv.conf` (`NGINX_ENTRYPOINT_LOCAL_RESOLVERS=1`), which on Fargate is the VPC resolver.
- **Messaging** goes through a managed RabbitMQ broker by default (ADR-0059): see [Message broker](#message-broker).
- **Secrets** (Neon credentials, broker address, Keycloak bootstrap admin password, API admin-client secret, SMTP
  password, and the optional [payment secrets](#payment-secrets-optional)) live in **Secrets Manager** (and in Terraform's state in HCP; the generated ones come
  from `random_password`), `recovery_window_in_days = 0`. No task receives a secret as a setting
  (ADR-0021):
  - the **API** and **Keycloak** tasks each run a `daprd` sidecar (`daprio/daprd`, pinned) with the
    component `secretstores.aws.secretmanager` (name `secretstore`, region only: credentials come
    from the task role through the AWS default chain). An init container (`dapr-init`) writes the
    component YAML into a task-level volume that daprd reads; daprd listens on loopback only;
  - each service has an IAM **task role** with `secretsmanager:GetSecretValue` on its own secrets'
    ARNs only (`app_secret_names` in `infra/aws/modules/secrets/main.tf`; no wildcards). The **web** reads no secret and
    has no task role;
  - the API loads `ConnectionStrings--db`, `ConnectionStrings--dbDirect`,
    `ConnectionStrings--rabbitmq`, `Keycloak--AdminClientSecret` and (optional) `Smtp--Password`, `Stripe--SecretKey` and
    `Stripe--WebhookSecret` at startup; Keycloak's entrypoint
    loads the secrets listed in `DAPR_SECRETS` into its environment (same names and code as Azure).
- **Neon** is identical to the Azure root (`infra/shared/modules/neon`): one project per deployment, databases
  `birrapoint` and `keycloak`, 6 h point-in-time recovery on the free plan.
- **Tags.** Every resource carries the provider `default_tags`: `var.tags` (`application=birrapoint`,
  `managed-by=terraform`) plus `environment=<lower-cased environment>`, which cannot be overridden
  through `var.tags`. The teardown sweep selects resources by tag, so applying this change to an
  existing deployment adds the `environment` tag in place (no replacement).

## Prerequisites

### Accounts and credentials

Create them in this order.

| # | Service | What to create | Used by | Where it goes |
|---|---|---|---|---|
| 1 | **AWS** | An account **dedicated to BirraPoint** (one environment per account and region) and an administrator identity able to create VPC, ECS, ELB, CloudFront, IAM, Secrets Manager, CloudWatch Logs and Cloud Map resources (administrator rights for the first deploy) | Terraform (all resources); teardown | `aws configure sso` / `aws sso login`, or access keys of an admin IAM user; `AWS_PROFILE` / `AWS_*` |
| 2 | **HCP Terraform** (free) | Organization + a workspace **for the AWS root** (not the Azure one), execution mode **Local** (see [Infrastructure state](#infrastructure-state)) | Terraform state | `TF_CLOUD_ORGANIZATION`, `TF_WORKSPACE` |
| 3 | HCP Terraform | **User token** (via `terraform login`, or `TF_TOKEN_app_terraform_io`) for your workstation | Local apply / teardown | `%APPDATA%\terraform.d\credentials.tfrc.json` (written by `terraform login`) |
| 4 | HCP Terraform | **Team token** for a team that can only access this workspace | `deploy-aws.yml` | GitHub environment secret `TF_API_TOKEN` |
| 5 | **Neon** | Account + **API key** (console, Account settings, API keys) | Terraform (Neon project, roles, databases); teardown | `NEON_API_KEY` env var; GitHub environment secret `NEON_API_KEY` |
| 6 | Neon | Organization id (`org-...`) from the organization settings, needed when your account uses organizations (Neon answers `org_id is required`; also when the key spans several organizations) | Terraform; teardown `-NeonOrgId` | `TF_VAR_neon_org_id`; GitHub variable `NEON_ORG_ID` |
| 7 | **Docker Hub** | Account (user or organization = image namespace) | Image hosting | `image_namespace` in `prod.tfvars`; GitHub variable `IMAGE_NAMESPACE` |
| 8 | Docker Hub | **Personal access token, Read & Write** | `ci.yml`, `release.yml` push images | GitHub secrets `DOCKERHUB_USERNAME`, `DOCKERHUB_TOKEN` |
| 9 | Docker Hub | **Read-only** access token (required: the apps always pull with credentials to avoid anonymous rate limits) | ECS image pull (`repositoryCredentials`); `deploy-aws.yml` image check | `dockerhub_token` (secrets file, see [Secrets and variables](#secrets-and-variables)); GitHub secret `DOCKERHUB_READ_TOKEN` |
| 10 | **SMTP provider** | Any SMTP relay: host, port (587 with STARTTLS), user name, password and a **verified sender address** | API emails (judge application decisions, entries, results), Keycloak mail | `smtp_*` in `prod.tfvars`; password in the secrets file / GitHub secret `SMTP_PASSWORD` |
| 11 | **AWS IAM** | OIDC provider for GitHub + role `birrapoint-github-deploy` (OIDC, no stored key) | `deploy-aws.yml` | GitHub environment secret `AWS_ROLE_ARN` |
| 12 | **GitHub** | Repository admin; `aws-production` environment with required reviewers | `deploy-aws.yml` approval gate | Repository settings |
| 13 | **CloudAMQP** | Account + **customer API key** (<https://customer.cloudamqp.com/apikeys>) | Terraform (broker instance); teardown. See [Message broker](#message-broker) | `CLOUDAMQP_APIKEY` env var; GitHub environment secret `CLOUDAMQP_APIKEY` |

Terraform generates every other secret itself: the Keycloak admin password, the API admin-client secret, the
CloudFront origin-verification secrets and the Neon role passwords. It stores them, and the broker address that
CloudAMQP returns, in Secrets Manager and in the HCP state.

**Neon plan.** The Free plan (100 CU-hours/month) suffices for low traffic or idle periods; use a paid plan
(Launch) before a live competition. See [Neon compute budget](#neon-compute-budget).

### Workstation tools

| Tool | Version | Needed for |
|---|---|---|
| AWS CLI v2 (`aws`) | current | Sign-in, verification, health checks, teardown sweep |
| Terraform | 1.14.3 (same as `deploy-aws.yml`; `>= 1.9` works) | Apply / destroy |
| GitHub CLI (`gh`) | current | Secrets, variables, workflow runs |
| PowerShell 7 + Pester 5 | n/a | `infra/aws/scripts/teardown.ps1` and its tests (the script also runs on Windows PowerShell 5.1) |

No local Docker is needed: images are built and published by GitHub Actions.

## Infrastructure state

State lives in **HCP Terraform**, which only stores it (execution mode **Local**: Terraform runs on your
workstation or the GitHub runner, never on HCP's servers).

- **One workspace per cloud and environment**, named `birrapoint-<cloud>-<env>` (R-109-09), so the AWS production
  workspace is `birrapoint-aws-prod` and is **not** the Azure one. It is selected with `TF_CLOUD_ORGANIZATION` and
  `TF_WORKSPACE`. Terraform workspaces inside one root are not used (ADR-0046).
- **Create it**: sign up at <https://app.terraform.io>, create (or reuse) an organization, then a workspace for the
  AWS root of type **CLI-driven workflow**. Workspace, Settings, General, **Execution Mode: Local**, save. If it
  stays on Remote, the apply runs on HCP's servers, which have no AWS credentials, and fails.
- **Personal login versus team token.** On a workstation run `terraform login` (a user token stored in
  `credentials.tfrc.json`) or set `TF_TOKEN_app_terraform_io`. `deploy-aws.yml` uses a **team token** in the
  `TF_API_TOKEN` environment secret: in HCP Terraform, organization Settings, Teams, create a team (e.g.
  `github-deploy-aws`) with access to the AWS workspace only, then create its team token. Team management may need a
  paid HCP plan; on the free plan fall back to an organization or user token and mind the warning below.
- **Environment guard.** The workspace must hold the environment you deploy or tear down. `deploy-aws.yml` guards
  that it holds the same environment as `BIRRAPOINT_ENVIRONMENT` and stops when it does not; `teardown.ps1` does the
  same (an empty state is allowed, an unreadable one aborts).
- **The state holds secrets.** It contains every generated production secret in plain text. Anyone with access to
  the workspace or a token for it can read them: scope the CI token to this workspace only, and never commit any
  secret.

## Secrets and variables

Non-secret inputs and secrets are kept apart.

| Where | What | In git |
|---|---|---|
| `infra/aws/environments/<env>/<env>.tfvars` | Every non-secret input: `region`, `image_namespace`, `smtp_host`, `smtp_port`, `smtp_username`, `smtp_from_address`, Neon and sizing settings, `messaging_transport`, `cloudamqp_plan`, `cloudamqp_region`, `messaging_poll_interval`, `messaging_outbox_query_delay`, `messaging_maintenance_interval` | yes; shared by a local apply and `deploy-aws.yml` |
| `infra/aws/environments/<env>/terraform.tfvars` | **Secrets only**: `smtp_password`, `dockerhub_username`, `dockerhub_token`; optional `stripe_secret_key`, `stripe_webhook_secret` | no (git-ignored, loaded automatically) |
| `TF_VAR_<name>` environment variables | The same secrets, instead of the file (e.g. `TF_VAR_smtp_password`); also `TF_VAR_neon_org_id` | no |
| Environment variables | `NEON_API_KEY` and `CLOUDAMQP_APIKEY` (never in a file), the AWS credential chain, `TF_CLOUD_ORGANIZATION`, `TF_WORKSPACE` | no |

Create the git-ignored file next to `prod.tfvars`:

```hcl
# infra/aws/environments/prod/terraform.tfvars  (never commit)
smtp_password = "<smtp password>"

# Required: the apps always pull images with Docker Hub credentials (anonymous pulls hit rate limits).
dockerhub_username = "<docker hub user>"
dockerhub_token    = "<read-only access token>"
```

Set a real `image_namespace` and the `smtp_*` values in `prod.tfvars` (`CHANGE-ME` is rejected by a validation) and
commit it through a PR:

```hcl
region            = "eu-central-1"
image_namespace   = "<docker hub user or org>"
smtp_host         = "<smtp host>"
smtp_port         = 587
smtp_username     = "<smtp user>"
smtp_from_address = "<verified sender>"
```

### Payment secrets (optional)

Payments stay off without them: organizers cannot connect a Stripe account ("Cobros" says it is not
available). Payments have not been checked against real Stripe: try one with a test account before setting prices.

| Terraform variable | GitHub `aws-production` environment secret | Stored in Secrets Manager as |
|---|---|---|
| `stripe_secret_key` | `STRIPE_SECRET_KEY` | `Stripe--SecretKey` |
| `stripe_webhook_secret` | `STRIPE_WEBHOOK_SECRET` | `Stripe--WebhookSecret` |

- **Both or neither.** With only one, the plan fails and names the missing one.
- **Key prefixes.** `sk_live_` or `rk_live_` in production; `sk_test_` or `rk_test_` elsewhere; `whsec_`
  for the webhook secret. Any other prefix stops the API at startup.
- **Live keys only here.** The deployed API runs as `Production`, whatever the environment name, and does
  not start with a test key. Terraform does not check this. Live keys belong to this deployment only,
  never to a developer machine.
- **Same values everywhere.** A local apply reads `terraform.tfvars` or `TF_VAR_*`; `deploy-aws.yml` reads the
  GitHub secrets. An apply without the values deletes the stored secrets and turns payments off.
- **Set them** with `gh secret set STRIPE_SECRET_KEY --env aws-production` and
  `gh secret set STRIPE_WEBHOOK_SECRET --env aws-production` (values prompted).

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
3. Apply (`gh workflow run deploy-aws.yml -f version=X.Y.Z`).
4. Restart the API, which reads secrets once at startup: `aws ecs update-service --cluster <ecs_cluster_name> --service <name> --force-new-deployment` for the `api` entry of `terraform output ecs_service_names`.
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

Same broker, variables and runbook as Azure: [Message broker](azure.md#message-broker) covers the account and key,
[limits, cost and plan changes](azure.md#limits-and-plan), and [failed messages](azure.md#failed-messages). On AWS:

- The instance is `birrapoint-<env>-aws-amqp`; its address is the Secrets Manager secret
  `ConnectionStrings--rabbitmq`, read only by the API.
- `cloudamqp_region` defaults to `amazon-web-services::eu-central-1`.
- Restart the API (after a replaced or recreated instance) with
  `aws ecs update-service --cluster birrapoint-prod-ecs --service birrapoint-prod-api --force-new-deployment`.
- **First apply**: untested against the real provider. Follow [First apply](azure.md#first-apply).

### Change a running deployment from the database transport

Human steps. Read [the Azure procedure](azure.md#change-a-running-deployment-from-the-database-transport): the
conditions, the SQL check, the refusal at startup (FR-398) and the outbox are the same. Replace its steps 3 to 5 with:

1. Stop the old version and wait until `running` is 0:

   ```powershell
   aws ecs update-service --cluster birrapoint-prod-ecs --service birrapoint-prod-api --desired-count 0
   aws ecs describe-services --cluster birrapoint-prod-ecs --services birrapoint-prod-api `
     --query "services[0].{desired:desiredCount,running:runningCount}"
   ```

2. Run the SQL check again. If messages wait, restart with `--desired-count 1`, wait and start over.
3. Deploy (`gh workflow run deploy-aws.yml -f version=X.Y.Z`, or a local `terraform apply`). Terraform sets
   `desired_count` back to 1.

An AWS deploy already stops the old task before it starts the new one. Stopping it by hand lets you run the check
while nothing writes.

### Go back to the database transport

Follow [the Azure procedure](azure.md#go-back-to-the-database-transport), stopping the old version as above.

## Layout

The Terraform root of an environment is `infra/aws/environments/<env>` (providers, backend, variables, wiring and
its tests). It composes the modules `infra/aws/modules/*` and the modules shared with Azure,
`infra/shared/modules/{neon,cloudamqp}`. Teardown lives in `infra/aws/scripts` (ADR-0046).

**Adding an environment** (for example staging): copy `infra/aws/environments/prod` to
`infra/aws/environments/<env>`, rename `prod.tfvars` to `<env>.tfvars` and set its values, then create the HCP
workspace `birrapoint-aws-<env>` (Local mode). The CI discovery job finds the new root without a workflow edit.
Deploy it with `BIRRAPOINT_ENVIRONMENT=<env>` (and `-Environment` for the teardown).
Run **one environment per AWS account and region** (see Troubleshooting and known limitations): use another
account or region for it.

## GitHub Actions setup

One-time configuration behind `deploy-aws.yml` (GitHub environment `aws-production`). Only this workflow creates or
changes AWS infrastructure in CI: it runs the same `terraform apply` as a workstation, so it can also create a
brand-new environment. The job authenticates to AWS with GitHub's OIDC token: no access key is stored anywhere.
Nothing here is stored in the repository. Commands are PowerShell, run from the repository root, with the AWS CLI v2
signed in as an administrator of the target account (`aws sso login`) and `gh auth login`.

### 1. Docker Hub (CI, release and deploy)

Shared by both clouds: follow [`ci-setup.md` §1](ci-setup.md#1-docker-hub-ci-release-and-deploys) first.
`DOCKERHUB_READ_TOKEN` (required, read-only) is read by `deploy-aws.yml`, which fails early without it. The Docker Hub secrets
(`DOCKERHUB_USERNAME`, `DOCKERHUB_READ_TOKEN`) must be repository secrets, not environment-scoped: the early check runs in
the `resolve` job, which has no environment.

### 2. HCP Terraform, Neon, CloudAMQP and SMTP

Create the AWS workspace and tokens as in [Infrastructure state](#infrastructure-state), then store the settings.
Values marked secret go to the `aws-production` environment (step 4).

| Kind | Name | Value |
|---|---|---|
| env secret | `AWS_ROLE_ARN` | Role ARN from step 3 |
| env secret | `TF_API_TOKEN` | HCP Terraform team token |
| env secret | `NEON_API_KEY` | Neon API key |
| env secret | `CLOUDAMQP_APIKEY` | CloudAMQP customer API key |
| env secret | `SMTP_PASSWORD` | SMTP relay password |
| env secret (optional) | `STRIPE_SECRET_KEY`, `STRIPE_WEBHOOK_SECRET` | [Payment secrets](#payment-secrets-optional), both or neither |
| secret (repository) | `DOCKERHUB_USERNAME` | Docker Hub user (already set for `ci.yml`) |
| secret (repository) | `DOCKERHUB_READ_TOKEN` | Read-only Docker Hub token |
| env variable | `TF_CLOUD_ORGANIZATION`, `TF_WORKSPACE` | HCP organization and the **AWS** workspace |
| env variable | `AWS_REGION` | Region of the deployment, default `eu-central-1`; must match `region` in `infra/aws/environments/<env>/<env>.tfvars` |
| env variable (optional) | `NEON_ORG_ID` | Neon organization id (not committed); needed when the account uses organizations |
| env variable (optional) | `BIRRAPOINT_ENVIRONMENT` | Environment name, default `PROD`; selects `infra/aws/environments/<env>/<env>.tfvars` |

Set the variables on the **environment** (step 4), not on the repository: a repository-level `TF_WORKSPACE` already
exists when the Azure deployment is configured, and an environment variable overrides it only for jobs that run in
that environment.

Non-secret inputs are **not** GitHub variables: they live in the committed `infra/aws/environments/<env>/<env>.tfvars`
(see [Secrets and variables](#secrets-and-variables)). `image_namespace` there is also what the Docker Hub existence
check uses. The HCP workspace must hold the same environment as `BIRRAPOINT_ENVIRONMENT`; the workflow stops when it
does not.

### 3. AWS identity for `deploy-aws.yml` (OIDC, no stored key)

A one-time setup in the AWS account, done once per account.

**IAM OIDC provider** for GitHub (once per account; skip if it exists):

```powershell
aws iam list-open-id-connect-providers
aws iam create-open-id-connect-provider `
  --url https://token.actions.githubusercontent.com `
  --client-id-list sts.amazonaws.com
```

AWS validates GitHub's certificate chain itself, so no thumbprint is needed.

**Role `birrapoint-github-deploy`**, trusted only by jobs of this repository that run in the `aws-production`
environment (the `sub` claim names the environment, not a branch; the environment's main-only branch policy in step 4
is what ties the role to `main`, so it is mandatory):

```powershell
$repo    = "jesuscorral/birrapoint"
$account = aws sts get-caller-identity --query Account --output text
$provider = "arn:aws:iam::${account}:oidc-provider/token.actions.githubusercontent.com"

$trust = @{
  Version   = "2012-10-17"
  Statement = @(@{
    Effect    = "Allow"
    Principal = @{ Federated = $provider }
    Action    = "sts:AssumeRoleWithWebIdentity"
    Condition = @{ StringEquals = @{
      "token.actions.githubusercontent.com:aud" = "sts.amazonaws.com"
      "token.actions.githubusercontent.com:sub" = "repo:${repo}:environment:aws-production"
    } }
  })
} | ConvertTo-Json -Depth 10
# Written without a BOM (Windows PowerShell 5.1's `Set-Content -Encoding utf8` adds one).
[IO.File]::WriteAllText("$PWD\trust.json", $trust, (New-Object Text.UTF8Encoding $false))

# 2 h sessions: an apply (CloudFront ~15 min) plus the health gate can outlast the 1 h default;
# deploy-aws.yml requests role-duration-seconds: 7200.
$roleArn = aws iam create-role --role-name birrapoint-github-deploy `
  --assume-role-policy-document file://trust.json --max-session-duration 7200 `
  --query Role.Arn --output text
Remove-Item trust.json

aws iam attach-role-policy --role-name birrapoint-github-deploy `
  --policy-arn arn:aws:iam::aws:policy/AdministratorAccess
$roleArn
```

**Permissions.** The role runs the whole apply: VPC, ECS, ALB, CloudFront, IAM roles and policies, Secrets Manager,
CloudWatch Logs and Cloud Map. `AdministratorAccess` is the recommendation **on an AWS account dedicated to
BirraPoint**, where the blast radius is the application itself. It can be tightened later: take the actions
CloudTrail records for a successful apply and teardown, or start from the service-level managed policies
(`AmazonEC2FullAccess`, `AmazonECS_FullAccess`, `ElasticLoadBalancingFullAccess`, `CloudFrontFullAccess`,
`SecretsManagerReadWrite`, `AWSCloudMapFullAccess`, `CloudWatchLogsFullAccess`) plus a scoped IAM policy limited to
`role/birrapoint-*`. Because of the secret names, run **one environment per AWS account and region**.

### 4. GitHub `aws-production` environment

```powershell
# Create the environment, restricted to deployments from main (MANDATORY: see step 3)
@{ deployment_branch_policy = @{ protected_branches = $false; custom_branch_policies = $true } } |
  ConvertTo-Json | gh api --method PUT "repos/$repo/environments/aws-production" --input - | Out-Null
gh api --method POST "repos/$repo/environments/aws-production/deployment-branch-policies" `
  -f name=main -f type=branch | Out-Null

# AWS role, as an environment secret (only jobs in `aws-production` can read it)
gh secret set AWS_ROLE_ARN --env aws-production --body $roleArn

# Terraform inputs from step 2 (values prompted)
gh secret set TF_API_TOKEN  --env aws-production
gh secret set NEON_API_KEY  --env aws-production
gh secret set CLOUDAMQP_APIKEY --env aws-production
gh secret set SMTP_PASSWORD --env aws-production
gh variable set TF_CLOUD_ORGANIZATION --env aws-production --body "<org>"
gh variable set TF_WORKSPACE          --env aws-production --body "birrapoint-aws-prod"
gh variable set AWS_REGION            --env aws-production --body "eu-central-1"
# Optional
gh variable set NEON_ORG_ID           --env aws-production --body "org-..."
gh variable set BIRRAPOINT_ENVIRONMENT --env aws-production --body "PROD"
```

`DOCKERHUB_USERNAME` is a repository secret already set for `ci.yml`; `DOCKERHUB_READ_TOKEN` (required) is read from
the repository too. Then add **required reviewers** in Settings, Environments, `aws-production`, Required reviewers.
With reviewers set, every deploy waits for an approval after its inputs (and the existence of the release images)
have been validated. Check that *Deployment branches and tags* shows only `main`. `deploy-aws.yml` also refuses to run
from any other branch.

### 5. The release bot and `main`

Shared by both clouds: see [`ci-setup.md` §2](ci-setup.md#2-the-release-bot-and-main).

## Deploy

### Phase A: first deploy from the workstation

**A1. Publish the images.** `deploy-aws.yml` and Terraform only pull images; they never build them.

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

**A3. Apply.** Sign in to AWS with an administrator identity, either SSO (recommended) or the access keys of an
admin IAM user:

```powershell
aws configure sso                       # once; name the profile, e.g. birrapoint-admin
aws sso login --profile birrapoint-admin
$env:AWS_PROFILE = "birrapoint-admin"
# alternative: $env:AWS_ACCESS_KEY_ID / AWS_SECRET_ACCESS_KEY (never commit or share them)
aws sts get-caller-identity             # confirm the account

terraform login                         # stores the HCP user token

$env:TF_CLOUD_ORGANIZATION = "<org>"
$env:TF_WORKSPACE          = "birrapoint-aws-prod"
$env:NEON_API_KEY          = "<neon api key>"
$env:CLOUDAMQP_APIKEY      = "<cloudamqp api key>"
$env:TF_VAR_neon_org_id    = "org-..."            # Neon organization (organization settings)

terraform -chdir=infra/aws/environments/prod init
# PowerShell splits an unquoted -var-file=...tfvars at the dot: keep the quotes.
terraform -chdir=infra/aws/environments/prod plan  "-var-file=prod.tfvars" "-var=release_version=X.Y.Z"
terraform -chdir=infra/aws/environments/prod apply "-var-file=prod.tfvars" "-var=release_version=X.Y.Z"
```

Bash:

```bash
terraform -chdir=infra/aws/environments/prod init
terraform -chdir=infra/aws/environments/prod apply -var-file=prod.tfvars -var release_version=X.Y.Z
```

`release_version` is always explicit (`latest` or `X.Y.Z`). The **first apply takes 15-20 minutes**: each CloudFront
distribution takes 5-10 minutes to deploy, and Keycloak's first start creates its schema on Neon and imports the
realm (health check grace period 10 minutes). Check progress with the commands in A4.

Outputs: `web_url`, `keycloak_url` (CloudFront domains), `environment`, `region`, `ecs_cluster_name`,
`ecs_service_names`, `neon_project_id`, `cloudamqp_instance_id`, `ecs_task_definition_arns`, and the sensitive `keycloak_admin_password`
(`terraform output -raw keycloak_admin_password`; temporary bootstrap user `admin`).

**A4. Verify.**

```powershell
terraform -chdir=infra/aws/environments/prod output web_url
terraform -chdir=infra/aws/environments/prod output keycloak_url
terraform -chdir=infra/aws/environments/prod output -raw keycloak_admin_password   # Keycloak admin, user "admin"
aws ecs describe-services --cluster birrapoint-prod-ecs `
  --services birrapoint-prod-api birrapoint-prod-web birrapoint-prod-kc `
  --query "services[].{service:serviceName,desired:desiredCount,running:runningCount,events:events[0:3].message}"
aws ecs wait services-stable --cluster birrapoint-prod-ecs --services birrapoint-prod-api birrapoint-prod-web birrapoint-prod-kc
```

CloudFront may need up to ~15 minutes after the apply before the new `*.cloudfront.net` domain answers everywhere; a
`403` or DNS error right after the apply is usually that.

1. Open `web_url` and create an organizer with the welcome page's "Crear cuenta de organizador" button (no seeded
   account exists in production; registering from the plain sign-in screen grants no role). Then publish a
   competition, apply as a judge and accept the application to check the API's SMTP.
2. Replace the temporary bootstrap Keycloak admin with a permanent one and delete it. The production image has no
   admin console (Admin REST API only): follow [`keycloak-admin.md`](keycloak-admin.md).
3. Check that `verifyEmail` works: the self-registration in step 1 must send a verification e-mail (the production
   realm requires SMTP, see the same page).

**First-apply checks** (background in Troubleshooting and known limitations):

- **Client address** (required, ADR-0053): see [Check the client address behind the
  proxies](#check-the-client-address-behind-the-proxies).
- **HSTS**: `curl -sI <web_url>` shows `strict-transport-security: max-age=31536000` (added by the CloudFront
  response headers policy, because the API never sees the original scheme).
- **Keycloak behind the proxy**: logging in to the PWA redirects to `keycloak_url` and back over https. If the
  redirects use `http` or the wrong host, check `KC_HOSTNAME` and the `Forwarded: proto=https` header added by the
  Keycloak distribution.
- **daprd logs**: look in the `/birrapoint/prod/api` and `/birrapoint/prod/keycloak` log groups (`daprd` stream
  prefix) for placement or scheduler connection retries; if present, add the flags that disable them.
- **Cloud Map**: the web tasks reach the API at `api.birrapoint-prod.local`; the PWA loading data proves the private
  DNS name resolves (`aws servicediscovery list-namespaces`).
- **60 s edge timeout**: both origins use `origin_read_timeout = 60`; a longer request returns a 504 from CloudFront
  (request a quota increase in Service Quotas).
- **Security group quota**: a first apply that fails with `RulesPerSecurityGroupLimitExceeded` needs a Service Quotas
  increase for "rules per security group" (the CloudFront managed prefix list counts one rule per entry).

### Check the client address behind the proxies

Run after the first deploy and after any change to the proxy chain (ADR-0053). The anonymous rate limit (120
requests per minute) is per visitor address, which the API reads `ForwardedHeaders__ClientIpHops = 3` entries deep
in `X-Forwarded-For`: CloudFront, ALB, nginx. **That number is deduced from documentation and unverified until
both checks pass**, in particular that the ALB runs in its default append mode.

Run the two checks with the commands in
[`azure.md`](azure.md#check-the-client-address-behind-the-proxies), using this deployment's `web_url`:

| Check | Pass | Fail means |
|---|---|---|
| (a) One client exhausts its quota, then a client on a different network calls | the second gets `200` | it gets `429`: one hop more than configured, everybody shares one quota |
| (b) 250 requests, each with a different forged `X-Forwarded-For` | some `429` | only `200`: one hop fewer than configured, the limit can be dodged |

If either check fails, change `ForwardedHeaders__ClientIpHops` in `infra/aws/environments/<env>/main.tf` (and its
plan test), apply, and run both again.

### Phase B: later deploys through GitHub Actions

Prepare once: the AWS role (step 3 above), the HCP team token ([Infrastructure state](#infrastructure-state)), and the
`aws-production` environment with secrets, variables, required reviewers and `main`-only branches (step 4).

```powershell
gh workflow run release.yml -f ref=main -f bump=patch      # new X.Y.Z (advances version.txt by a patch); ref may be a hotfix branch
gh workflow run deploy-aws.yml -f version=X.Y.Z                 # approve in the Actions tab
gh workflow run deploy-aws.yml -f version=X.Y.Z -f keycloak_version=X.Y.W   # per-component override / rollback
```

The workflow validates the version and checks that the images exist on Docker Hub. It waits for approval, then
guards that the HCP workspace holds the same environment. It then applies, writes a summary with the PWA and Keycloak
URLs and the deployed versions, and ends with a health gate (`.github/scripts/ecs-health.sh`): `aws ecs wait
services-stable`, retried up to three times because it gives up after 10 minutes, then a check that every service's
PRIMARY deployment is `COMPLETED` on the task definition in the `ecs_task_definition_arns` output. A deployment the
circuit breaker rolled back leaves the services "stable" on the old version, and the gate fails on it. If the gate
fails it prints the services' latest events; the same details are in the ECS console and in the
`/birrapoint/<env>/<service>` log groups. Rollback is an apply of the previous version.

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
built from an older baseline and logs `The database was built from a previous migration baseline (...)`. The ECS
service then never becomes stable (the circuit breaker rolls it back). The local fix (the Aspire "Reset database"
command, ADR-0041) does not exist in the cloud, so a human resets the database, **losing all application data**
(take a Neon branch or backup first if you need it):

1. Neon console, the project, **Databases**: drop and recreate the `birrapoint` database with the same owner role.
   Keep `keycloak` (users and realm live there; Terraform owns it).
2. Redeploy (Phase B) or force a new deployment of the API ECS service. Startup migrations then build every context
   from its own baseline.

The `birrapoint` database and role come from the `branch` block of `neon_project.main`; recreating the database with
the same name and owner role leaves the Terraform state without drift, so no `terraform apply` is needed.

### Tests

With no credentials: `terraform -chdir=infra/aws/environments/prod init -backend=false`, then
`terraform -chdir=infra/aws/environments/prod test` (mocked providers; every module under `infra/aws/modules/*` has
its own suite the same way), and the Pester tests of the teardown logic: `Invoke-Pester infra/aws/scripts/tests`
(Pester 5+). Both run in `infra.yml` when `infra/**` changes.

## Operate and tear down

### Restore: Neon point-in-time recovery (FR-047)

Same procedure as Azure ([Restore](azure.md#restore-neon-point-in-time-recovery-fr-047)) on the Neon project
`birrapoint-prod-aws-neon` (id: `terraform output neon_project_id`). To drop pooled connections afterwards, restart
the API and Keycloak services: `aws ecs update-service --cluster <ecs_cluster_name> --service <name>
--force-new-deployment` for the `api` and `keycloak` entries of `terraform output ecs_service_names`.

Erased personal data stays in the recovery history for `neon_history_retention_seconds` (default 6 hours), and in any
branch or dump until you delete it. A restore brings it back: repeat the erasures made after the restore point by
hand, following [Erasures after a restore](azure.md#erasures-after-a-restore). The one-off cleanup of the
[error queues](azure.md#error-queues-from-before-erasures-existed) applies here too.

### Tear down (wipes everything, data included)

```powershell
$env:NEON_API_KEY = "<key>"   # plus TF_CLOUD_ORGANIZATION, TF_WORKSPACE (the AWS workspace), terraform login, aws sso login
$env:CLOUDAMQP_APIKEY = "<key>"
./infra/aws/scripts/teardown.ps1 -WhatIf   # preview: lists what exists and what would be removed, changes nothing
./infra/aws/scripts/teardown.ps1           # wipes everything; type birrapoint-<env> to confirm (-Force skips it)
```

Always a full wipe, Neon data and broker messages included, independent from `infra/azure/scripts/teardown.ps1`. The script (Windows
PowerShell 5.1 and PowerShell 7; the decisions are in `Teardown.psm1`, tested in `infra/aws/scripts/tests`):

1. runs `terraform init` and **guards** the HCP workspace: it must hold the requested environment (or be empty); an
   unreadable state aborts. It also reads the `neon_project_id` and `cloudamqp_instance_id` outputs from the state;
2. shows what exists, asks for the typed confirmation, runs `terraform destroy` (no `-target`; the image variables
   get placeholders, the resolved region is always passed);
3. **sweeps** what the destroy left behind (it also continues when the destroy fails): Secrets Manager secrets
   (deleted without a recovery window), log groups `/birrapoint/<env>/`, ECS services and cluster, the ALB with
   listeners and target groups, the Cloud Map services and namespace, IAM roles, CloudFront distributions (disabled,
   then deleted: about 15 minutes) and the response headers policy, the VPC with its subnets, route tables, internet
   gateway and security groups, and the Neon project. Everything else is selected by **exact name and the tags
   `application=birrapoint`, `environment=<env>`**: a secret such as `ConnectionStrings--db` without those tags
   (another environment or application) is never touched. A VPC that contains VPC endpoints or NAT gateways is left
   in place and reported. **Neon is never selected by name alone** (the Neon account is shared with the Azure
   deployment): only the project id read from the state is deleted, after the Neon API confirms that its name is
   exactly `birrapoint-<env>-aws-neon`; another name (for example Azure's `birrapoint-<env>-neon`) is refused. With an
   empty state the script only reports name matches; to delete one, pass `-NeonProjectId <id>` (its name must still
   match). The CloudAMQP instance `birrapoint-<env>-aws-amqp` follows the same rules (state id or
   `-CloudAmqpInstanceId <id>`, name checked, only the instance list read);
4. removes the local `.terraform` folder and verifies through the resource groups tagging API
   (`aws resourcegroupstaggingapi get-resources`, in the region and in `us-east-1` for the global CloudFront), probes
   the three IAM roles with `aws iam get-role` (it is not certain that the tagging API indexes IAM roles) and checks
   the Neon project and the CloudAMQP instance by id, so that nothing of the deployment is left; otherwise it lists it and exits non-zero. The
   tagging index can lag a few minutes behind a deletion, so re-run the script (it is idempotent). Deregistered ECS
   task definitions stay visible forever and are ignored.

Region: `-Region`, then `AWS_REGION` / `AWS_DEFAULT_REGION`, then `region` in the var file (a mismatch with the var
file's region aborts, unless `-Region` is given); the resolved region is always passed to `terraform destroy`. Not
touched: accounts, tokens, Docker Hub images, GitHub secrets, the IAM OIDC provider and deploy role, the HCP workspace
itself. The next deploy is just step A3 (or Phase B) again. Manual alternative:
`terraform -chdir=infra/aws/environments/prod destroy "-var-file=prod.tfvars" "-var=release_version=latest"`.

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
| Keycloak health check | `/health/ready` validates the pooled DB connections on every call (measured, Keycloak 26.2: `/health/live` and `/health/started` do not touch the DB) | the ALB target group checks `/health/live`; the lost signal is "database unreachable" in the check (Keycloak still fails requests itself) |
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
   nothing, so no old table is dropped. The new ECS task does not start and the previous one keeps serving and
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
2. **During** the deploy nothing else is needed: ECS stops the old task before starting the new one.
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

- **Apply runs on HCP and fails with no AWS credentials**: the workspace is on Remote. Set Execution Mode to Local.
- **`org_id is required` from Neon**: set `TF_VAR_neon_org_id` (or the `NEON_ORG_ID` variable in CI).
- **API service never becomes stable with `The database was built from a previous migration baseline`**: see
  [After a migration-baseline change](#after-a-migration-baseline-change).
- **Default CloudFront domains**: URLs are `https://dxxxx.cloudfront.net` (ADR-0023); a custom domain needs its own
  ADR. The realm's redirect URIs are derived from `SPA_URL` at import, so the realm is imported with the right
  domain on the first start.
- **The ALB is reachable only through CloudFront** (prefix list + secret header). A rule on the CloudFront managed
  prefix list counts one entry per prefix against the security group's "rules per security group" quota (default 60).
  If the first apply fails with `RulesPerSecurityGroupLimitExceeded`, request a quota increase (Service Quotas, VPC).
- **`Forwarded` header**: Keycloak builds its URLs from `KC_HOSTNAME` and the scheme from `Forwarded: proto=https`;
  verify login redirects on the first real apply. The web nginx forwards the ALB's `X-Forwarded-Proto: http` to the
  API, so the API sees `http` for the original scheme and ASP.NET's `UseHsts` never emits
  `Strict-Transport-Security`. HSTS is therefore added by CloudFront: a `birrapoint-<env>-security` response headers
  policy (max-age one year, no subdomains, override) on both distributions. The public URLs the API needs come from
  `Frontend__BaseUrl` and `Keycloak__Authority`.
- **60 s limit at the edge**: both CloudFront origins use `origin_read_timeout = 60`, the maximum without a quota
  increase (default 30 s). nginx allows 120 s on `/api/`, so a request that takes longer than 60 s gets a 504 from
  CloudFront; request an increase of the "Response timeout per origin" quota (Service Quotas) if that happens.
- **daprd on Fargate (first apply check)**: the sidecar runs with `--enable-metrics=false` and loopback-only
  listeners. Flags to disable the placement/scheduler connection in standalone mode could not be confirmed for Dapr
  1.16, so none are set: on the first real apply, check the `daprd` log group for placement or scheduler connection
  retries and add the flags if present.
- **One environment per AWS account and region**: the Dapr component reads the exact secret names the apps ask for
  (`ConnectionStrings--db`, `keycloak-db-password`, ...) and has no name prefix option, so the application secrets
  are not environment-qualified.
- **API deployments stop the old task first** (SignalR has no backplane): expect a brief API outage on each rollout.
  `deployment_circuit_breaker` rolls back a task that fails to start.
- **No container health checks, no API probe**: the Keycloak and API images have no curl, so an ECS `healthCheck`
  command could not run, and the API has no ALB target group (it is reached through Cloud Map), so nothing probes it.
  The ALB checks web (`/`) and Keycloak (`/health/live` on port 9000; `/health/ready` validates DB connections and
  would keep Neon awake). A crashing API is restarted by ECS only when the process exits; `ecs-health.sh` and the
  circuit breaker judge a rollout by the task staying RUNNING. The API's `/alive` (no dependencies) and `/health`
  (checks Postgres, 503 when unreachable, wakes Neon) are for manual diagnostics only, for example
  `curl http://<api task ip>:8080/alive` from a task in the VPC; never wire `/health` into a probe (ADR-0025).
- **Realm changes after the first start are not applied** (same as Azure): the realm is imported once; see
  [`keycloak-admin.md`](keycloak-admin.md) to update a client through the Admin REST API.
- **Telemetry today**: console logs go to CloudWatch (`/birrapoint/<env>/<component>`, 30 days). The API exports
  OpenTelemetry (OTLP) only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; none is configured and no paid telemetry
  resource is created. Validating this on ECS is still pending.
- Public task IPs without NAT trade network isolation for cost; the security groups are the only inbound control.
  Container Insights is off to save cost.
- **Cost** (ADR-0023): about 85-100 USD/month: ALB ~18, Fargate incl. two `daprd` sidecars ~55, public IPv4
  addresses ~15, CloudFront ~0 at this traffic. Azure Container Apps is cheaper.

## Checklist

- [ ] AWS account dedicated to BirraPoint, administrator access (SSO or admin keys)
- [ ] HCP organization + AWS workspace `birrapoint-aws-<env>` in **Local** mode; `terraform login` done
- [ ] Neon API key (+ org id if needed)
- [ ] CloudAMQP account + customer API key; region confirmed for the plan
- [ ] Docker Hub account + Read & Write token in GitHub; `IMAGE_NAMESPACE` variable
- [ ] `latest` images (merge to `main`) and a release `X.Y.Z` (`release.yml`)
- [ ] SMTP credentials + verified sender
- [ ] `prod.tfvars` filled and merged (`region`, `image_namespace`, `smtp_*`)
- [ ] Git-ignored `terraform.tfvars` (or `TF_VAR_*`) with `smtp_password`, `dockerhub_username`, `dockerhub_token`
- [ ] First local `init` + `apply`; app reachable, application decision email received
- [ ] First-apply checks: client address, HSTS, Keycloak redirects, daprd logs, Cloud Map, 60 s timeout, SG quota
- [ ] Keycloak `admin` password changed
- [ ] IAM OIDC provider + role `birrapoint-github-deploy`
- [ ] HCP team token
- [ ] GitHub `aws-production` environment: secrets, variables, reviewers, `main`-only
- [ ] `deploy-aws.yml` run end to end

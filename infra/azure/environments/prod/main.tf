locals {
  # Every deployed resource is named birrapoint-<environment>-<resource acronym> (ADR-0021);
  # the environment is lower-cased because Container Apps names only allow lowercase.
  environment = lower(var.environment)
  name_prefix = "birrapoint-${local.environment}"
  names = {
    resource_group            = "${local.name_prefix}-rg"
    log_analytics_workspace   = "${local.name_prefix}-log"
    container_app_environment = "${local.name_prefix}-cae"
    key_vault                 = coalesce(var.key_vault_name, "${local.name_prefix}-kv")
    api                       = "${local.name_prefix}-api"
    web                       = "${local.name_prefix}-web"
    keycloak                  = "${local.name_prefix}-kc"
    neon_project              = "${local.name_prefix}-neon"
    # The CloudAMQP account is shared with the AWS root, whose instance is birrapoint-<environment>-aws-amqp.
    cloudamqp_instance = "${local.name_prefix}-amqp"
  }

  # Dapr app ids; the secret store component is scoped to these.
  dapr_app_ids = {
    api      = local.names.api
    keycloak = local.names.keycloak
  }

  # Container App FQDNs are deterministic from the environment's default domain, so each app can
  # be told the others' URLs without a dependency cycle between the app resources.
  default_domain = module.platform.default_domain
  web_url        = "https://${local.names.web}.${local.default_domain}"
  keycloak_url   = "https://${local.names.keycloak}.${local.default_domain}"
  # The API has internal ingress only: reachable from inside the environment, never publicly.
  api_internal_url = "https://${local.names.api}.internal.${local.default_domain}"

  # Image per component: "latest" -> birrapoint-<c>:latest, X.Y.Z -> birrapoint-<c>-release:X.Y.Z.
  image_versions = {
    api      = coalesce(var.api_version, var.release_version)
    web      = coalesce(var.web_version, var.release_version)
    keycloak = coalesce(var.keycloak_version, var.release_version)
  }
  images = {
    for component, version in local.image_versions :
    component => version == "latest" ? "docker.io/${var.image_namespace}/birrapoint-${component}:latest" : "docker.io/${var.image_namespace}/birrapoint-${component}-release:${version}"
  }
}

data "azurerm_client_config" "current" {}

# Generated secrets: never in the repo or a tfvars file, only in (remote, encrypted) state and in
# Key Vault (module key_vault).
resource "random_password" "keycloak_admin" {
  length  = 32
  special = false
}

resource "random_password" "api_admin_client_secret" {
  length  = 48
  special = false
}

module "platform" {
  source = "../../modules/platform"

  resource_group_name            = local.names.resource_group
  location                       = var.location
  log_analytics_workspace_name   = local.names.log_analytics_workspace
  container_app_environment_name = local.names.container_app_environment
  tags                           = var.tags
}

# Production PostgreSQL on Neon (R-18/FR-047), shared by both clouds.
module "neon" {
  source = "../../../shared/modules/neon"

  project_name              = local.names.neon_project
  region                    = var.neon_region
  history_retention_seconds = var.neon_history_retention_seconds
  org_id                    = var.neon_org_id
}

# Message broker on CloudAMQP (FR-403, ADR-0059), shared by both clouds. It exists also with
# messaging_transport = "Postgres": going back must not delete messages that still wait in it.
module "cloudamqp" {
  source = "../../../shared/modules/cloudamqp"

  name   = local.names.cloudamqp_instance
  plan   = var.cloudamqp_plan
  region = var.cloudamqp_region
}

module "key_vault" {
  source = "../../modules/key-vault"

  name                         = local.names.key_vault
  location                     = module.platform.location
  resource_group_name          = module.platform.resource_group_name
  tenant_id                    = data.azurerm_client_config.current.tenant_id
  tags                         = var.tags
  officer_principal_ids        = concat([data.azurerm_client_config.current.object_id], var.key_vault_secrets_officer_principal_ids)
  container_app_environment_id = module.platform.container_app_environment_id
  dapr_secret_store_name       = var.dapr_secret_store_name
  dapr_app_ids                 = local.dapr_app_ids
  app_principal_ids = {
    api      = module.api.principal_id
    keycloak = module.keycloak.principal_id
  }
  api_db_pooled           = module.neon.api_db_pooled
  api_db_direct           = module.neon.api_db_direct
  rabbitmq_url            = module.cloudamqp.url
  api_admin_client_secret = random_password.api_admin_client_secret.result
  keycloak_db_password    = module.neon.keycloak_role_password
  keycloak_admin_password = random_password.keycloak_admin.result
  smtp_password           = var.smtp_password
  stripe_secret_key       = var.stripe_secret_key
  stripe_webhook_secret   = var.stripe_webhook_secret
}

# The three Container Apps (FR-046). The images carry no configuration or secrets (FR-043):
# configuration arrives as environment variables, secrets are read from Key Vault through the Dapr
# secret store with each app's system-assigned managed identity (module key_vault, ADR-0021).

# --- Backend API: internal ingress only, reached through the web app's nginx reverse proxy -----

module "api" {
  source = "../../modules/container-app"

  name                         = local.names.api
  container_app_environment_id = module.platform.container_app_environment_id
  resource_group_name          = module.platform.resource_group_name
  tags                         = var.tags
  registry_username            = var.dockerhub_username
  registry_password            = var.dockerhub_token

  # The first revision must find its secrets in the vault.
  wait_for = module.key_vault.secret_ids

  # Secrets (ConnectionStrings:db/dbDirect/rabbitmq, Keycloak:AdminClientSecret, Smtp:Password) are read
  # from the Dapr secret store at startup (Dapr__SecretStore below). No app port: the sidecar only
  # serves the app's own calls to it.
  dapr = {
    app_id = local.dapr_app_ids.api
  }

  ingress = {
    external_enabled = false
    target_port      = 8080
  }

  # Exactly one replica: SignalR has no backplane and the DispatchJob worker is designed for a
  # single consumer (R-06), so this app does not scale out, and never scales to zero (the
  # worker must keep draining the job queue).
  min_replicas = 1
  max_replicas = 1

  container_name = "api"
  image          = local.images.api
  cpu            = 0.5
  memory         = "1Gi"

  # Probes hit /alive (liveness: no dependencies), NEVER /health: that one checks Postgres and a
  # probe every few seconds would keep the Neon compute awake 24/7 (ADR-0025). A failed
  # startup probe leaves the new revision unready, which the deploy's wait-revisions gate
  # reports. Startup budget: 10 failures x 25 s = 250 s, above the worst case of
  # migrations on start plus Dapr secret retries (~200 s); ACA caps failure_count_threshold
  # at 10, so the period carries the budget. Readiness and liveness only start afterwards.
  probes = {
    startup = {
      transport               = "HTTP"
      port                    = 8080
      path                    = "/alive"
      interval_seconds        = 25
      timeout                 = 5
      failure_count_threshold = 10
    }
    readiness = {
      transport               = "HTTP"
      port                    = 8080
      path                    = "/alive"
      interval_seconds        = 10
      timeout                 = 5
      failure_count_threshold = 3
    }
    liveness = {
      transport               = "HTTP"
      port                    = 8080
      path                    = "/alive"
      interval_seconds        = 30
      timeout                 = 5
      failure_count_threshold = 3
    }
  }

  env = [
    { name = "ASPNETCORE_ENVIRONMENT", value = "Production" },
    # Keeps the telemetry service.name / role name stable across the host project rename (ADR-0044).
    { name = "OTEL_SERVICE_NAME", value = "BirraPoint.Api" },
    { name = "Dapr__SecretStore", value = module.key_vault.dapr_component_name },
    { name = "Database__MigrateOnStartup", value = "true" },
    { name = "Keycloak__Authority", value = "${local.keycloak_url}/realms/birrapoint" },
    { name = "Keycloak__ApiAudience", value = "birrapoint-api" },
    { name = "Keycloak__AdminClientId", value = "birrapoint-api-admin" },
    { name = "Messaging__Transport__Type", value = var.messaging_transport },
    { name = "Messaging__Transport__PollingInterval", value = var.messaging_poll_interval },
    { name = "Messaging__Outbox__QueryDelay", value = var.messaging_outbox_query_delay },
    { name = "Messaging__Transport__MaintenanceInterval", value = var.messaging_maintenance_interval },
    { name = "Smtp__Host", value = var.smtp_host },
    { name = "Smtp__Port", value = tostring(var.smtp_port) },
    { name = "Smtp__Username", value = var.smtp_username },
    { name = "Smtp__UseStartTls", value = tostring(var.smtp_use_starttls) },
    { name = "Smtp__From", value = "BirraPoint <${var.smtp_from_address}>" },
    { name = "Frontend__BaseUrl", value = local.web_url },
    # Proxies that append to X-Forwarded-For before the request reaches the API: web ingress,
    # nginx, API internal ingress. The anonymous rate limit keys on the visitor's address (FR-192).
    { name = "ForwardedHeaders__ClientIpHops", value = "3" },
  ]
}

# --- Keycloak: public ingress for login flows (R-19) ---------------------------------------------

module "keycloak" {
  source = "../../modules/container-app"

  name                         = local.names.keycloak
  container_app_environment_id = module.platform.container_app_environment_id
  resource_group_name          = module.platform.resource_group_name
  tags                         = var.tags
  registry_username            = var.dockerhub_username
  registry_password            = var.dockerhub_token

  # The first revision must find its secrets in the vault.
  wait_for = module.key_vault.secret_ids

  # The image's entrypoint (infra/keycloak/dapr-secrets) loads the secrets listed in DAPR_SECRETS
  # from the Dapr secret store into Keycloak's environment before starting it.
  dapr = {
    app_id = local.dapr_app_ids.keycloak
  }

  ingress = {
    external_enabled = true
    target_port      = 8080
  }

  min_replicas = 1
  max_replicas = 1

  container_name = "keycloak"
  image          = local.images.keycloak
  cpu            = 1
  memory         = "2Gi"

  probes = {
    # First start imports the realm and creates Keycloak's schema on Neon - allow it time.
    startup = {
      transport               = "HTTP"
      port                    = 9000
      path                    = "/health/started"
      interval_seconds        = 10
      failure_count_threshold = 30
    }
    # /health/live, not /health/ready: ready validates the pooled DB connections on every probe
    # (~10 s), which would keep Neon compute awake 24/7 (Neon compute budget in the deployment docs).
    readiness = {
      transport = "HTTP"
      port      = 9000
      path      = "/health/live"
    }
    liveness = {
      transport = "HTTP"
      port      = 9000
      path      = "/health/live"
    }
  }

  env = [
    { name = "KC_DB_URL", value = module.neon.keycloak_jdbc_url },
    { name = "KC_DB_USERNAME", value = module.neon.keycloak_role_name },
    { name = "KC_HOSTNAME", value = local.keycloak_url },
    # TLS terminates at the ACA ingress, which forwards plain HTTP with X-Forwarded-* headers.
    { name = "KC_HTTP_ENABLED", value = "true" },
    { name = "KC_PROXY_HEADERS", value = "xforwarded" },
    { name = "KC_BOOTSTRAP_ADMIN_USERNAME", value = "admin" },
    # Seconds between Keycloak's housekeeping tasks (expired revoked tokens, events, sessions;
    # default 900). Each run wakes Neon for at least its 5 min suspend delay (ADR-0025).
    { name = "KC_SPI_SCHEDULED_INTERVAL", value = "21600" },
    # ${VAR:default} placeholders in the imported realm (infra/keycloak/birrapoint-realm.json).
    { name = "SPA_URL", value = local.web_url },
    { name = "SMTP_HOST", value = var.smtp_host },
    { name = "SMTP_PORT", value = tostring(var.smtp_port) },
    { name = "SMTP_FROM", value = var.smtp_from_address },
    { name = "SMTP_AUTH", value = tostring(var.smtp_username != "") },
    { name = "SMTP_STARTTLS", value = tostring(var.smtp_use_starttls) },
    { name = "SMTP_USER", value = var.smtp_username },
    # Secrets: environment variable = Key Vault secret, read through Dapr at container start.
    { name = "DAPR_SECRET_STORE", value = module.key_vault.dapr_component_name },
    { name = "DAPR_SECRETS", value = join(",", [for env, secret in module.key_vault.keycloak_secret_env : "${env}=${secret}"]) },
    # Below the startup probe's 300 s budget (10 s x 30), so a vault that stays unreadable fails
    # the container cleanly instead of the probe killing Keycloak mid-boot.
    { name = "DAPR_SECRETS_TIMEOUT_SECONDS", value = "180" },
  ]
}

# --- Frontend: public ingress; nginx serves the PWA and proxies /api + /hubs to the API ---------

module "web" {
  source = "../../modules/container-app"

  name                         = local.names.web
  container_app_environment_id = module.platform.container_app_environment_id
  resource_group_name          = module.platform.resource_group_name
  tags                         = var.tags
  registry_username            = var.dockerhub_username
  registry_password            = var.dockerhub_token

  ingress = {
    external_enabled = true
    target_port      = 8080
  }

  min_replicas = var.web_min_replicas
  max_replicas = 3

  container_name = "web"
  image          = local.images.web
  cpu            = 0.25
  memory         = "0.5Gi"

  env = [
    { name = "API_UPSTREAM", value = local.api_internal_url },
    { name = "KEYCLOAK_URL", value = local.keycloak_url },
  ]
}

# Plan-level tests of the prod environment root (FR-117): variable validations, image selection end to end,
# wiring between modules (names, URLs, environment values) and the rules the root decides (probes, Dapr).
# Every provider is mocked, so no credentials are needed:
#   terraform -chdir=infra/azure/environments/prod init -backend=false && terraform -chdir=infra/azure/environments/prod test

mock_provider "azurerm" {
  # Provider-side validation rejects the random strings mocks generate for UUID attributes.
  mock_data "azurerm_client_config" {
    defaults = {
      tenant_id       = "00000000-0000-0000-0000-000000000001"
      object_id       = "00000000-0000-0000-0000-000000000002"
      client_id       = "00000000-0000-0000-0000-000000000003"
      subscription_id = "00000000-0000-0000-0000-000000000004"
    }
  }

  mock_resource "azurerm_container_app" {
    defaults = {
      identity = {
        type         = "SystemAssigned"
        principal_id = "00000000-0000-0000-0000-000000000005"
        tenant_id    = "00000000-0000-0000-0000-000000000001"
      }
    }
  }
}
mock_provider "neon" {}
mock_provider "cloudamqp" {}
mock_provider "random" {}
mock_provider "time" {}

variables {
  image_namespace    = "acme"
  smtp_host          = "smtp.example.com"
  smtp_from_address  = "no-reply@example.com"
  smtp_password      = "not-a-real-password"
  dockerhub_username = "hubuser"
  dockerhub_token    = "dckr_pat_fake"
  environment        = "PROD"
  release_version    = "latest"
}

run "empty_dockerhub_username_is_rejected" {
  command = plan

  variables {
    dockerhub_username = ""
  }

  expect_failures = [var.dockerhub_username]
}

run "blank_dockerhub_username_is_rejected" {
  command = plan

  variables {
    dockerhub_username = "   "
  }

  expect_failures = [var.dockerhub_username]
}

run "empty_dockerhub_token_is_rejected" {
  command = plan

  variables {
    dockerhub_token = ""
  }

  expect_failures = [var.dockerhub_token]
}

run "blank_dockerhub_token_is_rejected" {
  command = plan

  variables {
    dockerhub_token = "  "
  }

  expect_failures = [var.dockerhub_token]
}

run "registry_credentials_always_wired" {
  command = plan

  assert {
    condition = alltrue([for app in [module.api.registry, module.web.registry, module.keycloak.registry] :
      length(app) == 1 && one(app).server == "docker.io" && one(app).username == "hubuser" && one(app).password_secret_name == "dockerhub-token"
    ])
    error_message = "every Container App must pull from docker.io with the Docker Hub credentials"
  }
}

run "latest_images_when_requested" {
  command = plan

  assert {
    condition     = module.api.container.image == "docker.io/acme/birrapoint-api:latest"
    error_message = "api must default to docker.io/<ns>/birrapoint-api:latest"
  }
  assert {
    condition     = module.web.container.image == "docker.io/acme/birrapoint-web:latest"
    error_message = "web must default to docker.io/<ns>/birrapoint-web:latest"
  }
  assert {
    condition     = module.keycloak.container.image == "docker.io/acme/birrapoint-keycloak:latest"
    error_message = "keycloak must default to docker.io/<ns>/birrapoint-keycloak:latest"
  }
}

run "released_version_uses_release_repositories" {
  command = plan

  variables {
    release_version = "1.2.3"
  }

  assert {
    condition     = module.api.container.image == "docker.io/acme/birrapoint-api-release:1.2.3"
    error_message = "api must use the -release repository for X.Y.Z"
  }
  assert {
    condition     = module.web.container.image == "docker.io/acme/birrapoint-web-release:1.2.3"
    error_message = "web must use the -release repository for X.Y.Z"
  }
  assert {
    condition     = module.keycloak.container.image == "docker.io/acme/birrapoint-keycloak-release:1.2.3"
    error_message = "keycloak must use the -release repository for X.Y.Z"
  }
}

run "per_component_override" {
  command = plan

  variables {
    release_version  = "1.2.3"
    api_version      = "1.3.0"
    keycloak_version = "latest"
  }

  assert {
    condition     = module.api.container.image == "docker.io/acme/birrapoint-api-release:1.3.0"
    error_message = "api_version must override release_version for the API only"
  }
  assert {
    condition     = module.web.container.image == "docker.io/acme/birrapoint-web-release:1.2.3"
    error_message = "web must keep release_version"
  }
  assert {
    condition     = module.keycloak.container.image == "docker.io/acme/birrapoint-keycloak:latest"
    error_message = "keycloak_version = latest must select the CI image"
  }
}

run "invalid_release_version_is_rejected" {
  command = plan

  variables {
    release_version = "v1.2"
  }

  expect_failures = [var.release_version]
}

run "invalid_component_version_is_rejected" {
  command = plan

  variables {
    api_version = "1.2"
  }

  expect_failures = [var.api_version]
}

run "resource_names_follow_the_convention" {
  command = plan

  assert {
    condition     = module.platform.resource_group_name == "birrapoint-prod-rg"
    error_message = "resource group must be birrapoint-prod-rg"
  }
  assert {
    condition     = module.key_vault.name == "birrapoint-prod-kv"
    error_message = "key vault must be birrapoint-prod-kv"
  }
  assert {
    condition     = module.api.name == "birrapoint-prod-api" && module.web.name == "birrapoint-prod-web" && module.keycloak.name == "birrapoint-prod-kc"
    error_message = "container apps must be birrapoint-prod-api/-web/-kc"
  }
  assert {
    condition     = module.platform.container_app_environment_name == "birrapoint-prod-cae" && module.platform.log_analytics_workspace_name == "birrapoint-prod-log"
    error_message = "environment and workspace must be birrapoint-prod-cae/-log"
  }
  assert {
    condition     = module.neon.project_name == "birrapoint-prod-neon"
    error_message = "neon project must be birrapoint-prod-neon"
  }
}

run "release_version_is_required" {
  command = plan

  variables {
    release_version = null
  }

  expect_failures = [var.release_version]
}

run "placeholder_image_namespace_is_rejected" {
  command = plan

  variables {
    image_namespace = "CHANGE-ME"
  }

  expect_failures = [var.image_namespace]
}

run "messaging_poll_interval_defaults_to_ten_minutes" {
  command = plan

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Messaging__Transport__PollingInterval"] == ["00:10:00"]
    error_message = "the API must receive Messaging__Transport__PollingInterval=00:10:00 by default"
  }
}

run "messaging_poll_interval_is_configurable" {
  command = plan

  variables {
    messaging_poll_interval = "00:02:00"
  }

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Messaging__Transport__PollingInterval"] == ["00:02:00"]
    error_message = "messaging_poll_interval must reach the API container"
  }
}

run "invalid_messaging_poll_interval_is_rejected" {
  command = plan

  variables {
    messaging_poll_interval = "10m"
  }

  expect_failures = [var.messaging_poll_interval]
}

run "zero_messaging_poll_interval_is_rejected" {
  command = plan

  variables {
    messaging_poll_interval = "00:00:00"
  }

  expect_failures = [var.messaging_poll_interval]
}

run "messaging_outbox_query_delay_defaults_to_ten_minutes" {
  command = plan

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Messaging__Outbox__QueryDelay"] == ["00:10:00"]
    error_message = "the API must receive Messaging__Outbox__QueryDelay=00:10:00 by default"
  }
}

run "messaging_outbox_query_delay_is_configurable" {
  command = plan

  variables {
    messaging_outbox_query_delay = "00:02:00"
  }

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Messaging__Outbox__QueryDelay"] == ["00:02:00"]
    error_message = "messaging_outbox_query_delay must reach the API container"
  }
}

run "invalid_messaging_outbox_query_delay_is_rejected" {
  command = plan

  variables {
    messaging_outbox_query_delay = "10m"
  }

  expect_failures = [var.messaging_outbox_query_delay]
}

run "zero_messaging_outbox_query_delay_is_rejected" {
  command = plan

  variables {
    messaging_outbox_query_delay = "00:00:00"
  }

  expect_failures = [var.messaging_outbox_query_delay]
}

run "messaging_maintenance_interval_defaults_to_ten_minutes" {
  command = plan

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Messaging__Transport__MaintenanceInterval"] == ["00:10:00"]
    error_message = "the API must receive Messaging__Transport__MaintenanceInterval=00:10:00 by default"
  }
}

run "messaging_maintenance_interval_is_configurable" {
  command = plan

  variables {
    messaging_maintenance_interval = "00:02:00"
  }

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Messaging__Transport__MaintenanceInterval"] == ["00:02:00"]
    error_message = "messaging_maintenance_interval must reach the API container"
  }
}

run "invalid_messaging_maintenance_interval_is_rejected" {
  command = plan

  variables {
    messaging_maintenance_interval = "10m"
  }

  expect_failures = [var.messaging_maintenance_interval]
}

run "zero_messaging_maintenance_interval_is_rejected" {
  command = plan

  variables {
    messaging_maintenance_interval = "00:00:00"
  }

  expect_failures = [var.messaging_maintenance_interval]
}

run "keycloak_housekeeping_interval_keeps_neon_asleep" {
  command = plan

  assert {
    condition     = [for e in module.keycloak.container.env : e.value if e.name == "KC_SPI_SCHEDULED_INTERVAL"] == ["21600"]
    error_message = "Keycloak housekeeping must run every 6 h, not the 15 min default (Neon compute budget, ADR-0025)"
  }
}

# --- API health probes (FR-048) ------------------------------------------------------------

run "api_probes_use_alive_never_health" {
  command = plan

  assert {
    condition     = module.api.container.startup_probe[0].path == "/alive" && module.api.container.readiness_probe[0].path == "/alive" && module.api.container.liveness_probe[0].path == "/alive"
    error_message = "the API startup, readiness and liveness probes must all use /alive"
  }
  assert {
    condition     = alltrue([for c in [module.api.container, module.keycloak.container, module.web.container] : alltrue([for p in concat(c.startup_probe, c.readiness_probe, c.liveness_probe) : !contains(["/health", "/health/ready"], p.path)])])
    error_message = "no probe may use /health or /health/ready: its Postgres check would keep Neon awake 24/7 (ADR-0025)"
  }
  assert {
    condition     = alltrue([for p in [module.api.container.startup_probe[0], module.api.container.readiness_probe[0], module.api.container.liveness_probe[0]] : p.port == 8080 && p.transport == "HTTP"])
    error_message = "the API probes must be HTTP on the container port 8080"
  }
}

run "api_startup_probe_covers_migrations_and_dapr_retries" {
  command = plan

  assert {
    condition     = module.api.container.startup_probe[0].interval_seconds * module.api.container.startup_probe[0].failure_count_threshold >= 240 && module.api.container.startup_probe[0].failure_count_threshold <= 10
    error_message = "the startup budget must be at least 240 s (migrations + Dapr secret retries, ~200 s worst case) with a threshold within ACA's limit of 10"
  }
}

# --- Wiring between modules ---------------------------------------------------------------------

run "key_vault_name_override_reaches_the_vault" {
  command = plan

  variables {
    key_vault_name = "birrapoint-prod-kv-x7"
  }

  assert {
    condition     = module.key_vault.name == "birrapoint-prod-kv-x7"
    error_message = "key_vault_name must override the default vault name"
  }
}

run "invalid_key_vault_name_is_rejected" {
  command = plan

  variables {
    key_vault_name = "kv-"
  }

  expect_failures = [var.key_vault_name]
}

run "invalid_environment_is_rejected" {
  command = plan

  variables {
    environment = "1PROD"
  }

  expect_failures = [var.environment]
}

run "environment_is_lower_cased_in_every_name" {
  command = plan

  variables {
    environment = "Dev"
  }

  assert {
    condition     = module.platform.resource_group_name == "birrapoint-dev-rg" && module.key_vault.name == "birrapoint-dev-kv" && module.api.name == "birrapoint-dev-api" && module.neon.project_name == "birrapoint-dev-neon"
    error_message = "every resource must be named birrapoint-<lower-cased environment>-<acronym> (ADR-0021)"
  }
}

run "neon_org_id_reaches_the_project" {
  command = plan

  variables {
    neon_org_id = "org-test-1"
  }

  assert {
    condition     = module.neon.org_id == "org-test-1"
    error_message = "neon_org_id must be passed to the Neon project"
  }
}

run "apps_receive_each_others_urls" {
  command = plan

  # The default domain is only known after apply: a fixed one lets the plan show every URL.
  override_module {
    target = module.platform
    outputs = {
      resource_group_name            = "birrapoint-prod-rg"
      location                       = "northeurope"
      container_app_environment_id   = "/subscriptions/00000000-0000-0000-0000-000000000004/resourceGroups/birrapoint-prod-rg/providers/Microsoft.App/managedEnvironments/birrapoint-prod-cae"
      default_domain                 = "test.northeurope.azurecontainerapps.io"
      log_analytics_workspace_name   = "birrapoint-prod-log"
      container_app_environment_name = "birrapoint-prod-cae"
    }
  }

  assert {
    condition     = [for e in module.web.container.env : e.value if e.name == "API_UPSTREAM"] == ["https://birrapoint-prod-api.internal.test.northeurope.azurecontainerapps.io"]
    error_message = "the web app must proxy to the API's internal URL"
  }
  assert {
    condition     = [for e in module.web.container.env : e.value if e.name == "KEYCLOAK_URL"] == ["https://birrapoint-prod-kc.test.northeurope.azurecontainerapps.io"]
    error_message = "the web app must be told Keycloak's public URL"
  }
  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Keycloak__Authority"] == ["https://birrapoint-prod-kc.test.northeurope.azurecontainerapps.io/realms/birrapoint"]
    error_message = "the API must validate tokens against the birrapoint realm of Keycloak"
  }
  assert {
    condition     = [for e in module.keycloak.container.env : e.value if e.name == "SPA_URL"] == ["https://birrapoint-prod-web.test.northeurope.azurecontainerapps.io"]
    error_message = "Keycloak must be told the PWA's public URL"
  }
}

run "dapr_secret_store_is_shared_by_the_apps_that_read_secrets" {
  command = plan

  variables {
    dapr_secret_store_name = "vaultstore"
  }

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Dapr__SecretStore"] == ["vaultstore"] && [for e in module.keycloak.container.env : e.value if e.name == "DAPR_SECRET_STORE"] == ["vaultstore"]
    error_message = "the API and Keycloak must read secrets from the configured Dapr secret store"
  }
  assert {
    condition     = module.key_vault.dapr_component_name == "vaultstore" && toset(module.key_vault.dapr_component_scopes) == toset([module.api.dapr[0].app_id, module.keycloak.dapr[0].app_id])
    error_message = "the secret store component must be scoped to the API and Keycloak Dapr app ids"
  }
  assert {
    condition     = length(module.web.dapr) == 0
    error_message = "the web app has no Dapr sidecar and no secret"
  }
}

run "keycloak_reads_the_secrets_the_vault_holds" {
  command = plan

  assert {
    condition     = toset(split(",", one([for e in module.keycloak.container.env : e.value if e.name == "DAPR_SECRETS"]))) == toset(["KC_DB_PASSWORD=keycloak-db-password", "KC_BOOTSTRAP_ADMIN_PASSWORD=keycloak-bootstrap-admin-password", "API_ADMIN_CLIENT_SECRET=Keycloak--AdminClientSecret", "SMTP_PASSWORD=Smtp--Password"])
    error_message = "Keycloak's DAPR_SECRETS must map each environment variable to its Key Vault secret (SMTP_PASSWORD only when a password is configured)"
  }
  assert {
    condition     = contains(module.key_vault.secret_names, "Smtp--Password")
    error_message = "the SMTP password secret must exist when smtp_password is set"
  }
}

run "no_smtp_password_means_no_smtp_secret_end_to_end" {
  command = plan

  variables {
    smtp_password = ""
  }

  assert {
    condition     = !contains(module.key_vault.secret_names, "Smtp--Password") && !strcontains(one([for e in module.keycloak.container.env : e.value if e.name == "DAPR_SECRETS"]), "SMTP_PASSWORD")
    error_message = "without smtp_password neither the vault secret nor Keycloak's SMTP_PASSWORD mapping may exist"
  }
}

run "each_vault_secret_receives_its_own_source" {
  command = plan

  variables {
    smtp_password         = "smtp-source"
    stripe_secret_key     = "stripe-key-source"
    stripe_webhook_secret = "stripe-webhook-source"
  }

  # Distinct known values per source: a swap between two inputs of the key_vault module (for
  # instance pooled and direct connection string) must fail an assertion below.
  override_module {
    target = module.neon
    outputs = {
      project_id             = "neon-project"
      project_name           = "birrapoint-prod-neon"
      api_db_pooled          = "neon-pooled"
      api_db_direct          = "neon-direct"
      keycloak_jdbc_url      = "jdbc:postgresql://example/keycloak"
      keycloak_role_name     = "keycloak"
      keycloak_role_password = "neon-keycloak-role"
      org_id                 = null
    }
  }
  override_module {
    target = module.cloudamqp
    outputs = {
      instance_id   = "1234"
      instance_name = "birrapoint-prod-amqp"
      url           = "amqps://broker-source"
    }
  }
  override_resource {
    target          = random_password.keycloak_admin
    override_during = plan
    values = {
      result = "random-keycloak-admin"
    }
  }
  override_resource {
    target          = random_password.api_admin_client_secret
    override_during = plan
    values = {
      result = "random-api-admin-client"
    }
  }

  assert {
    condition     = nonsensitive(module.key_vault.secret_values["ConnectionStrings--db"]) == "neon-pooled"
    error_message = "ConnectionStrings--db must hold the pooled connection string"
  }
  assert {
    condition     = nonsensitive(module.key_vault.secret_values["ConnectionStrings--dbDirect"]) == "neon-direct"
    error_message = "ConnectionStrings--dbDirect must hold the direct connection string"
  }
  assert {
    condition     = nonsensitive(module.key_vault.secret_values["ConnectionStrings--rabbitmq"]) == "amqps://broker-source"
    error_message = "ConnectionStrings--rabbitmq must hold the address of the CloudAMQP instance"
  }
  assert {
    condition     = nonsensitive(module.key_vault.secret_values["Keycloak--AdminClientSecret"]) == "random-api-admin-client"
    error_message = "Keycloak--AdminClientSecret must hold the generated admin client secret, not the bootstrap admin password"
  }
  assert {
    condition     = nonsensitive(module.key_vault.secret_values["keycloak-bootstrap-admin-password"]) == "random-keycloak-admin"
    error_message = "keycloak-bootstrap-admin-password must hold the generated bootstrap admin password"
  }
  assert {
    condition     = nonsensitive(module.key_vault.secret_values["keycloak-db-password"]) == "neon-keycloak-role"
    error_message = "keycloak-db-password must hold the Keycloak database role password"
  }
  assert {
    condition     = nonsensitive(module.key_vault.secret_values["Smtp--Password"]) == "smtp-source"
    error_message = "Smtp--Password must hold smtp_password"
  }
  assert {
    condition     = nonsensitive(module.key_vault.secret_values["Stripe--SecretKey"]) == "stripe-key-source" && nonsensitive(module.key_vault.secret_values["Stripe--WebhookSecret"]) == "stripe-webhook-source"
    error_message = "each payment secret must hold its own variable"
  }
}

# FR-192: the anonymous rate limit partitions by visitor address, so the API must skip the three
# proxies (web ingress, nginx, API ingress) when it reads X-Forwarded-For.
run "api_skips_the_three_proxies_to_find_the_client_address" {
  command = plan

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "ForwardedHeaders__ClientIpHops"] == ["3"]
    error_message = "the API must receive ForwardedHeaders__ClientIpHops=3"
  }
  assert {
    condition     = length([for e in concat(module.web.container.env, module.keycloak.container.env) : e if e.name == "ForwardedHeaders__ClientIpHops"]) == 0
    error_message = "only the API reads ForwardedHeaders__ClientIpHops"
  }
}

# --- Payment secrets (US53, FR-212) -------------------------------------------------------------

# The overrides make every container setting known during the plan, so all of them can be checked.
run "stripe_secrets_are_stored_and_are_no_plain_setting" {
  command = plan

  override_module {
    target = module.platform
    outputs = {
      resource_group_name            = "birrapoint-prod-rg"
      location                       = "northeurope"
      container_app_environment_id   = "/subscriptions/00000000-0000-0000-0000-000000000004/resourceGroups/birrapoint-prod-rg/providers/Microsoft.App/managedEnvironments/birrapoint-prod-cae"
      default_domain                 = "test.northeurope.azurecontainerapps.io"
      log_analytics_workspace_name   = "birrapoint-prod-log"
      container_app_environment_name = "birrapoint-prod-cae"
    }
  }
  override_module {
    target = module.neon
    outputs = {
      project_id             = "neon-project"
      project_name           = "birrapoint-prod-neon"
      api_db_pooled          = "neon-pooled"
      api_db_direct          = "neon-direct"
      keycloak_jdbc_url      = "jdbc:postgresql://example/keycloak"
      keycloak_role_name     = "keycloak"
      keycloak_role_password = "neon-keycloak-role"
      org_id                 = null
    }
  }
  override_module {
    target = module.cloudamqp
    outputs = {
      instance_id   = "1234"
      instance_name = "birrapoint-prod-amqp"
      url           = "amqps://broker-source"
    }
  }

  variables {
    stripe_secret_key     = "not-a-real-key"
    stripe_webhook_secret = "not-a-real-webhook-secret"
  }

  assert {
    condition     = contains(module.key_vault.secret_names, "Stripe--SecretKey") && contains(module.key_vault.secret_names, "Stripe--WebhookSecret")
    error_message = "both payment secrets must be in the secret store"
  }
  assert {
    condition     = !strcontains(jsonencode([for c in [module.api.container, module.web.container, module.keycloak.container] : [for e in c.env : e.value]]), "not-a-real-key") && !strcontains(jsonencode([for c in [module.api.container, module.web.container, module.keycloak.container] : [for e in c.env : e.value]]), "not-a-real-webhook-secret")
    error_message = "no container may receive a payment secret as a setting"
  }
  assert {
    condition     = !strcontains(jsonencode([for c in [module.api.container, module.web.container, module.keycloak.container] : [for e in c.env : e.value]]), "amqps://")
    error_message = "no container may receive the address of the broker as a setting (FR-404)"
  }
  assert {
    condition     = !strcontains(jsonencode([for c in [module.api.container, module.web.container, module.keycloak.container] : [for e in c.env : e.value]]), "Stripe--")
    error_message = "Keycloak must not be told to load a payment secret"
  }
}

run "no_stripe_keys_means_payments_off" {
  command = plan

  assert {
    condition     = !contains(module.key_vault.secret_names, "Stripe--SecretKey") && !contains(module.key_vault.secret_names, "Stripe--WebhookSecret")
    error_message = "without payment keys no payment secret may exist"
  }
}

run "stripe_secret_key_without_webhook_secret_is_rejected" {
  command = plan

  variables {
    stripe_secret_key = "not-a-real-key"
  }

  expect_failures = [var.stripe_webhook_secret]
}

run "stripe_webhook_secret_without_secret_key_is_rejected" {
  command = plan

  variables {
    stripe_webhook_secret = "not-a-real-webhook-secret"
  }

  expect_failures = [var.stripe_webhook_secret]
}

# --- Message broker (US94, FR-403 to FR-405) --------------------------------------------------------

run "the_api_uses_rabbitmq_by_default" {
  command = plan

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Messaging__Transport__Type"] == ["RabbitMq"]
    error_message = "the API must receive Messaging__Transport__Type=RabbitMq by default"
  }
  assert {
    condition     = module.cloudamqp.instance_name == "birrapoint-prod-amqp"
    error_message = "the CloudAMQP instance must be birrapoint-prod-amqp: both clouds share the account, and teardown.ps1 checks the name"
  }
  assert {
    condition     = module.cloudamqp.plan == "lemur" && module.cloudamqp.region == "amazon-web-services::eu-west-1"
    error_message = "the instance must use the free plan and its default region"
  }
}

run "the_way_back_to_postgres_keeps_the_instance" {
  command = plan

  variables {
    messaging_transport = "Postgres"
  }

  assert {
    condition     = [for e in module.api.container.env : e.value if e.name == "Messaging__Transport__Type"] == ["Postgres"] && module.cloudamqp.instance_name == "birrapoint-prod-amqp"
    error_message = "messaging_transport must reach the API, and the instance must stay: it may still hold messages"
  }
}

run "the_plan_and_region_of_the_broker_are_settings" {
  command = plan

  variables {
    cloudamqp_plan   = "bunny-1"
    cloudamqp_region = "azure-arm::northeurope"
  }

  assert {
    condition     = module.cloudamqp.plan == "bunny-1" && module.cloudamqp.region == "azure-arm::northeurope"
    error_message = "cloudamqp_plan and cloudamqp_region must reach the instance"
  }
}

run "unknown_messaging_transport_is_rejected" {
  command = plan

  variables {
    messaging_transport = "Kafka"
  }

  expect_failures = [var.messaging_transport]
}

run "a_plan_of_another_broker_is_rejected" {
  command = plan

  variables {
    cloudamqp_plan = "lemming"
  }

  expect_failures = [var.cloudamqp_plan]
}

run "a_region_without_provider_is_rejected" {
  command = plan

  variables {
    cloudamqp_region = "eu-central-1"
  }

  expect_failures = [var.cloudamqp_region]
}

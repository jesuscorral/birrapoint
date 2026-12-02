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
      identity = [{
        type         = "SystemAssigned"
        principal_id = "00000000-0000-0000-0000-000000000005"
        tenant_id    = "00000000-0000-0000-0000-000000000001"
      }]
    }
  }
}
mock_provider "neon" {}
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
    condition = alltrue([for app in [azurerm_container_app.api, azurerm_container_app.web, azurerm_container_app.keycloak] :
      length(app.registry) == 1 && one(app.registry).server == "docker.io" && one(app.registry).username == "hubuser" && one(app.registry).password_secret_name == "dockerhub-token"
    ])
    error_message = "every Container App must pull from docker.io with the Docker Hub credentials"
  }
}

run "latest_images_when_requested" {
  command = plan

  assert {
    condition     = module.api.azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-api:latest"
    error_message = "api must default to docker.io/<ns>/birrapoint-api:latest"
  }
  assert {
    condition     = module.web.azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-web:latest"
    error_message = "web must default to docker.io/<ns>/birrapoint-web:latest"
  }
  assert {
    condition     = module.keycloak.azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-keycloak:latest"
    error_message = "keycloak must default to docker.io/<ns>/birrapoint-keycloak:latest"
  }
}

run "released_version_uses_release_repositories" {
  command = plan

  variables {
    release_version = "1.2.3"
  }

  assert {
    condition     = module.api.azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-api-release:1.2.3"
    error_message = "api must use the -release repository for X.Y.Z"
  }
  assert {
    condition     = module.web.azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-web-release:1.2.3"
    error_message = "web must use the -release repository for X.Y.Z"
  }
  assert {
    condition     = module.keycloak.azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-keycloak-release:1.2.3"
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
    condition     = module.api.azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-api-release:1.3.0"
    error_message = "api_version must override release_version for the API only"
  }
  assert {
    condition     = module.web.azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-web-release:1.2.3"
    error_message = "web must keep release_version"
  }
  assert {
    condition     = module.keycloak.azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-keycloak:latest"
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
    condition     = module.platform.azurerm_resource_group.main.name == "birrapoint-prod-rg"
    error_message = "resource group must be birrapoint-prod-rg"
  }
  assert {
    condition     = module.key_vault.azurerm_key_vault.main.name == "birrapoint-prod-kv"
    error_message = "key vault must be birrapoint-prod-kv"
  }
  assert {
    condition     = module.api.azurerm_container_app.this.name == "birrapoint-prod-api" && module.web.azurerm_container_app.this.name == "birrapoint-prod-web" && module.keycloak.azurerm_container_app.this.name == "birrapoint-prod-kc"
    error_message = "container apps must be birrapoint-prod-api/-web/-kc"
  }
  assert {
    condition     = module.platform.azurerm_container_app_environment.main.name == "birrapoint-prod-cae" && module.platform.azurerm_log_analytics_workspace.main.name == "birrapoint-prod-log"
    error_message = "environment and workspace must be birrapoint-prod-cae/-log"
  }
  assert {
    condition     = module.neon.neon_project.main.name == "birrapoint-prod-neon"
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

run "dispatch_poll_interval_defaults_to_one_hour" {
  command = plan

  assert {
    condition     = [for e in module.api.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "Dispatch__SafetyNetPollInterval"] == ["01:00:00"]
    error_message = "the API must receive Dispatch__SafetyNetPollInterval=01:00:00 by default (Neon compute budget)"
  }
}

run "dispatch_poll_interval_is_configurable" {
  command = plan

  variables {
    dispatch_poll_interval = "00:05:00"
  }

  assert {
    condition     = [for e in module.api.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "Dispatch__SafetyNetPollInterval"] == ["00:05:00"]
    error_message = "dispatch_poll_interval must reach the API container"
  }
}

run "invalid_dispatch_poll_interval_is_rejected" {
  command = plan

  variables {
    dispatch_poll_interval = "30s"
  }

  expect_failures = [var.dispatch_poll_interval]
}

run "zero_dispatch_poll_interval_is_rejected" {
  command = plan

  variables {
    dispatch_poll_interval = "00:00:00"
  }

  expect_failures = [var.dispatch_poll_interval]
}

run "keycloak_housekeeping_interval_keeps_neon_asleep" {
  command = plan

  assert {
    condition     = [for e in module.keycloak.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "KC_SPI_SCHEDULED_INTERVAL"] == ["21600"]
    error_message = "Keycloak housekeeping must run every 6 h, not the 15 min default (Neon compute budget, ADR-0025)"
  }
}

# --- API health probes (FR-048) ------------------------------------------------------------

run "api_probes_use_alive_never_health" {
  command = plan

  assert {
    condition     = module.api.azurerm_container_app.this.template[0].container[0].startup_probe[0].path == "/alive" && module.api.azurerm_container_app.this.template[0].container[0].readiness_probe[0].path == "/alive" && module.api.azurerm_container_app.this.template[0].container[0].liveness_probe[0].path == "/alive"
    error_message = "the API startup, readiness and liveness probes must all use /alive"
  }
  assert {
    condition     = alltrue([for c in concat(module.api.azurerm_container_app.this.template[0].container, module.keycloak.azurerm_container_app.this.template[0].container, module.web.azurerm_container_app.this.template[0].container) : alltrue([for p in concat(c.startup_probe, c.readiness_probe, c.liveness_probe) : !contains(["/health", "/health/ready"], p.path)])])
    error_message = "no probe may use /health or /health/ready: its Postgres check would keep Neon awake 24/7 (ADR-0025)"
  }
  assert {
    condition     = alltrue([for p in [module.api.azurerm_container_app.this.template[0].container[0].startup_probe[0], module.api.azurerm_container_app.this.template[0].container[0].readiness_probe[0], module.api.azurerm_container_app.this.template[0].container[0].liveness_probe[0]] : p.port == 8080 && p.transport == "HTTP"])
    error_message = "the API probes must be HTTP on the container port 8080"
  }
}

run "api_startup_probe_covers_migrations_and_dapr_retries" {
  command = plan

  assert {
    condition     = module.api.azurerm_container_app.this.template[0].container[0].startup_probe[0].interval_seconds * module.api.azurerm_container_app.this.template[0].container[0].startup_probe[0].failure_count_threshold >= 240 && module.api.azurerm_container_app.this.template[0].container[0].startup_probe[0].failure_count_threshold <= 10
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
    condition     = module.key_vault.azurerm_key_vault.main.name == "birrapoint-prod-kv-x7"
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
    condition     = module.platform.azurerm_resource_group.main.name == "birrapoint-dev-rg" && module.key_vault.azurerm_key_vault.main.name == "birrapoint-dev-kv" && module.api.azurerm_container_app.this.name == "birrapoint-dev-api" && module.neon.neon_project.main.name == "birrapoint-dev-neon"
    error_message = "every resource must be named birrapoint-<lower-cased environment>-<acronym> (ADR-0021)"
  }
}

run "neon_org_id_reaches_the_project" {
  command = plan

  variables {
    neon_org_id = "org-test-1"
  }

  assert {
    condition     = module.neon.neon_project.main.org_id == "org-test-1"
    error_message = "neon_org_id must be passed to the Neon project"
  }
}

run "apps_receive_each_others_urls" {
  command = apply

  assert {
    condition     = [for e in module.web.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "API_UPSTREAM"] == ["https://birrapoint-prod-api.internal.${module.platform.azurerm_container_app_environment.main.default_domain}"]
    error_message = "the web app must proxy to the API's internal URL"
  }
  assert {
    condition     = [for e in module.web.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "KEYCLOAK_URL"] == ["https://birrapoint-prod-kc.${module.platform.azurerm_container_app_environment.main.default_domain}"]
    error_message = "the web app must be told Keycloak's public URL"
  }
  assert {
    condition     = [for e in module.api.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "Keycloak__Authority"] == ["https://birrapoint-prod-kc.${module.platform.azurerm_container_app_environment.main.default_domain}/realms/birrapoint"]
    error_message = "the API must validate tokens against the birrapoint realm of Keycloak"
  }
  assert {
    condition     = [for e in module.keycloak.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "SPA_URL"] == ["https://birrapoint-prod-web.${module.platform.azurerm_container_app_environment.main.default_domain}"]
    error_message = "Keycloak must be told the PWA's public URL"
  }
}

run "dapr_secret_store_is_shared_by_the_apps_that_read_secrets" {
  command = apply

  variables {
    dapr_secret_store_name = "vaultstore"
  }

  assert {
    condition     = [for e in module.api.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "Dapr__SecretStore"] == ["vaultstore"] && [for e in module.keycloak.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "DAPR_SECRET_STORE"] == ["vaultstore"]
    error_message = "the API and Keycloak must read secrets from the configured Dapr secret store"
  }
  assert {
    condition     = module.key_vault.azurerm_container_app_environment_dapr_component.secret_store.name == "vaultstore" && toset(module.key_vault.azurerm_container_app_environment_dapr_component.secret_store.scopes) == toset([module.api.azurerm_container_app.this.dapr[0].app_id, module.keycloak.azurerm_container_app.this.dapr[0].app_id])
    error_message = "the secret store component must be scoped to the API and Keycloak Dapr app ids"
  }
  assert {
    condition     = length(module.web.azurerm_container_app.this.dapr) == 0
    error_message = "the web app has no Dapr sidecar and no secret"
  }
}

run "keycloak_reads_the_secrets_the_vault_holds" {
  command = apply

  assert {
    condition     = toset(split(",", one([for e in module.keycloak.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "DAPR_SECRETS"]))) == toset(["KC_DB_PASSWORD=keycloak-db-password", "KC_BOOTSTRAP_ADMIN_PASSWORD=keycloak-bootstrap-admin-password", "API_ADMIN_CLIENT_SECRET=Keycloak--AdminClientSecret", "SMTP_PASSWORD=Smtp--Password"])
    error_message = "Keycloak's DAPR_SECRETS must map each environment variable to its Key Vault secret (SMTP_PASSWORD only when a password is configured)"
  }
  assert {
    condition     = contains(keys(module.key_vault.azurerm_key_vault_secret.app), "Smtp--Password")
    error_message = "the SMTP password secret must exist when smtp_password is set"
  }
}

run "no_smtp_password_means_no_smtp_secret_end_to_end" {
  command = apply

  variables {
    smtp_password = ""
  }

  assert {
    condition     = !contains(keys(module.key_vault.azurerm_key_vault_secret.app), "Smtp--Password") && !strcontains(one([for e in module.keycloak.azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "DAPR_SECRETS"]), "SMTP_PASSWORD")
    error_message = "without smtp_password neither the vault secret nor Keycloak's SMTP_PASSWORD mapping may exist"
  }
}

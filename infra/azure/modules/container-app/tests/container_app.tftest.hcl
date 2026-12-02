# Plan-level tests of the generic container-app module (FR-113): image, registry credentials,
# probes, environment, and the optional Dapr, ingress and probe blocks. The provider is mocked:
#   terraform -chdir=infra/azure/modules/container-app init -backend=false && terraform -chdir=infra/azure/modules/container-app test

mock_provider "azurerm" {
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

variables {
  name                         = "birrapoint-prod-api"
  container_app_environment_id = "/subscriptions/00000000-0000-0000-0000-000000000004/resourceGroups/birrapoint-prod-rg/providers/Microsoft.App/managedEnvironments/birrapoint-prod-cae"
  resource_group_name          = "birrapoint-prod-rg"
  tags                         = { application = "birrapoint" }
  registry_username            = "hubuser"
  registry_password            = "dckr_pat_fake"
  container_name               = "api"
  image                        = "docker.io/acme/birrapoint-api:latest"
  cpu                          = 0.5
  memory                       = "1Gi"
  min_replicas                 = 1
  max_replicas                 = 1
  dapr                         = { app_id = "birrapoint-prod-api" }
  ingress                      = { external_enabled = false, target_port = 8080 }
  probes = {
    startup   = { transport = "HTTP", port = 8080, path = "/alive", interval_seconds = 25, timeout = 5, failure_count_threshold = 10 }
    readiness = { transport = "HTTP", port = 8080, path = "/alive", interval_seconds = 10, timeout = 5, failure_count_threshold = 3 }
    liveness  = { transport = "HTTP", port = 8080, path = "/alive", interval_seconds = 30, timeout = 5, failure_count_threshold = 3 }
  }
  env = [
    { name = "ASPNETCORE_ENVIRONMENT", value = "Production" },
    { name = "Dispatch__SafetyNetPollInterval", value = "01:00:00" },
  ]
}

run "image_is_rendered_from_the_input" {
  command = plan

  variables {
    image = "docker.io/acme/birrapoint-api-release:1.2.3"
  }

  assert {
    condition     = azurerm_container_app.this.template[0].container[0].image == "docker.io/acme/birrapoint-api-release:1.2.3" && azurerm_container_app.this.template[0].container[0].name == "api"
    error_message = "the container must run exactly the image it is given"
  }
}

run "registry_credentials_always_wired" {
  command = plan

  assert {
    condition     = length(azurerm_container_app.this.registry) == 1 && one(azurerm_container_app.this.registry).server == "docker.io" && one(azurerm_container_app.this.registry).username == "hubuser" && one(azurerm_container_app.this.registry).password_secret_name == "dockerhub-token"
    error_message = "the app must pull from docker.io with the Docker Hub credentials"
  }
  assert {
    condition     = length(azurerm_container_app.this.secret) == 1 && one(azurerm_container_app.this.secret).name == "dockerhub-token"
    error_message = "the Docker Hub token must be the app's only secret (the platform needs it before any container starts)"
  }
}

run "identity_is_system_assigned" {
  command = plan

  assert {
    condition     = one(azurerm_container_app.this.identity).type == "SystemAssigned" && azurerm_container_app.this.revision_mode == "Single"
    error_message = "each app needs its own system-assigned identity and single-revision mode"
  }
}

run "api_style_probes_use_alive_never_health" {
  command = plan

  assert {
    condition     = azurerm_container_app.this.template[0].container[0].startup_probe[0].path == "/alive" && azurerm_container_app.this.template[0].container[0].readiness_probe[0].path == "/alive" && azurerm_container_app.this.template[0].container[0].liveness_probe[0].path == "/alive"
    error_message = "the startup, readiness and liveness probes must render the given path"
  }
  assert {
    condition     = alltrue([for p in concat(azurerm_container_app.this.template[0].container[0].startup_probe, azurerm_container_app.this.template[0].container[0].readiness_probe, azurerm_container_app.this.template[0].container[0].liveness_probe) : !contains(["/health", "/health/ready"], p.path)])
    error_message = "no probe may use /health or /health/ready (ADR-0025)"
  }
  assert {
    condition     = alltrue([for p in [azurerm_container_app.this.template[0].container[0].startup_probe[0], azurerm_container_app.this.template[0].container[0].readiness_probe[0], azurerm_container_app.this.template[0].container[0].liveness_probe[0]] : p.port == 8080 && p.transport == "HTTP"])
    error_message = "the probes must be HTTP on the given port"
  }
}

run "startup_probe_budget_is_rendered" {
  command = plan

  assert {
    condition     = azurerm_container_app.this.template[0].container[0].startup_probe[0].interval_seconds * azurerm_container_app.this.template[0].container[0].startup_probe[0].failure_count_threshold == 250 && azurerm_container_app.this.template[0].container[0].startup_probe[0].failure_count_threshold <= 10
    error_message = "the startup budget (interval x failures) must reach the probe unchanged, within ACA's limit of 10 failures"
  }
}

run "probe_fields_not_given_stay_unset" {
  command = plan

  variables {
    probes = {
      startup   = { transport = "HTTP", port = 9000, path = "/health/started", interval_seconds = 10, failure_count_threshold = 30 }
      readiness = { transport = "HTTP", port = 9000, path = "/health/live" }
    }
  }

  assert {
    condition     = azurerm_container_app.this.template[0].container[0].startup_probe[0].timeout == null && azurerm_container_app.this.template[0].container[0].startup_probe[0].interval_seconds == 10
    error_message = "a probe field that is not given must not be sent"
  }
  assert {
    condition     = length(azurerm_container_app.this.template[0].container[0].readiness_probe) == 1 && length(azurerm_container_app.this.template[0].container[0].liveness_probe) == 0
    error_message = "only the given probes may exist"
  }
}

run "environment_keeps_the_given_order" {
  command = plan

  assert {
    condition     = [for e in azurerm_container_app.this.template[0].container[0].env : e.name] == ["ASPNETCORE_ENVIRONMENT", "Dispatch__SafetyNetPollInterval"]
    error_message = "environment variables must keep the order they are given in"
  }
  assert {
    condition     = [for e in azurerm_container_app.this.template[0].container[0].env : e.value if e.name == "Dispatch__SafetyNetPollInterval"] == ["01:00:00"]
    error_message = "environment values must reach the container unchanged"
  }
}

run "optional_blocks_are_absent_when_not_given" {
  command = plan

  variables {
    name   = "birrapoint-prod-web"
    dapr   = null
    probes = {}
    env    = []
  }

  assert {
    condition     = length(azurerm_container_app.this.dapr) == 0
    error_message = "an app without a dapr input must have no Dapr sidecar"
  }
  assert {
    condition     = length(azurerm_container_app.this.template[0].container[0].startup_probe) == 0 && length(azurerm_container_app.this.template[0].container[0].readiness_probe) == 0 && length(azurerm_container_app.this.template[0].container[0].liveness_probe) == 0
    error_message = "an app without probes must have none"
  }
  assert {
    condition     = length(azurerm_container_app.this.template[0].container[0].env) == 0
    error_message = "an app without environment must have none"
  }
}

run "ingress_is_internal_or_external_as_given" {
  command = plan

  assert {
    condition     = azurerm_container_app.this.ingress[0].external_enabled == false && azurerm_container_app.this.ingress[0].target_port == 8080 && azurerm_container_app.this.ingress[0].transport == "auto" && azurerm_container_app.this.ingress[0].traffic_weight[0].latest_revision && azurerm_container_app.this.ingress[0].traffic_weight[0].percentage == 100
    error_message = "an internal ingress must send all traffic to the latest revision"
  }
}

run "external_ingress_and_scale_are_given" {
  command = plan

  variables {
    ingress      = { external_enabled = true, target_port = 8080 }
    min_replicas = 0
    max_replicas = 3
    cpu          = 0.25
    memory       = "0.5Gi"
  }

  assert {
    condition     = azurerm_container_app.this.ingress[0].external_enabled && azurerm_container_app.this.template[0].min_replicas == 0 && azurerm_container_app.this.template[0].max_replicas == 3 && azurerm_container_app.this.template[0].container[0].cpu == 0.25 && azurerm_container_app.this.template[0].container[0].memory == "0.5Gi"
    error_message = "ingress visibility, replicas and size must come from the inputs"
  }
}

run "wait_for_orders_the_app_after_its_dependencies" {
  command = plan

  variables {
    wait_for = ["secret-id-1", "secret-id-2"]
  }

  assert {
    condition     = azurerm_container_app.this.name == "birrapoint-prod-api"
    error_message = "a wait_for list must not change any attribute of the app"
  }
}

run "wait_for_must_not_be_null" {
  command = plan

  variables {
    wait_for = null
  }

  expect_failures = [azurerm_container_app.this]
}

run "outputs_expose_what_other_modules_need" {
  command = apply

  assert {
    condition     = output.name == "birrapoint-prod-api" && output.principal_id == "00000000-0000-0000-0000-000000000005"
    error_message = "the module must expose the app name and its managed identity's principal id"
  }
}

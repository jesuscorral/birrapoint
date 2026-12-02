# One Container App (FR-046), used for the API, Keycloak and the web frontend. The images carry no
# configuration or secrets (FR-043): configuration arrives as environment variables and secrets are
# read from Key Vault through the Dapr secret store with the app's system-assigned managed identity
# (the key-vault module, ADR-0021). Only the Docker Hub pull token is a Container Apps secret: the
# platform needs it before any container - and so any sidecar - can start.

resource "azurerm_container_app" "this" {
  name                         = var.name
  container_app_environment_id = var.container_app_environment_id
  resource_group_name          = var.resource_group_name
  revision_mode                = "Single"
  tags                         = var.tags

  # Orders this app after the resources named in wait_for (for instance, the first revision must
  # find its secrets in the vault) without a module-level depends_on, which would create a cycle
  # with the grants the vault gives to this app's identity.
  # This precondition exists only to create that ordering edge (ADR-0046): it reads var.wait_for so
  # the dependency reaches the resource. Do not remove it; .github/scripts/check-secret-ordering.sh
  # fails when the edge is lost.
  lifecycle {
    precondition {
      condition     = var.wait_for != null
      error_message = "wait_for must be a list (empty when the app waits for nothing)."
    }
  }

  identity {
    type = "SystemAssigned"
  }

  registry {
    server               = var.registry_server
    username             = var.registry_username
    password_secret_name = "dockerhub-token"
  }

  secret {
    name  = "dockerhub-token"
    value = var.registry_password
  }

  dynamic "dapr" {
    for_each = var.dapr == null ? [] : [var.dapr]

    content {
      app_id = dapr.value.app_id
    }
  }

  dynamic "ingress" {
    for_each = var.ingress == null ? [] : [var.ingress]

    content {
      external_enabled = ingress.value.external_enabled
      target_port      = ingress.value.target_port
      transport        = ingress.value.transport

      traffic_weight {
        latest_revision = true
        percentage      = 100
      }
    }
  }

  template {
    min_replicas = var.min_replicas
    max_replicas = var.max_replicas

    container {
      name   = var.container_name
      image  = var.image
      cpu    = var.cpu
      memory = var.memory

      dynamic "startup_probe" {
        for_each = var.probes.startup == null ? [] : [var.probes.startup]

        content {
          transport               = startup_probe.value.transport
          port                    = startup_probe.value.port
          path                    = startup_probe.value.path
          interval_seconds        = startup_probe.value.interval_seconds
          timeout                 = startup_probe.value.timeout
          failure_count_threshold = startup_probe.value.failure_count_threshold
        }
      }

      dynamic "readiness_probe" {
        for_each = var.probes.readiness == null ? [] : [var.probes.readiness]

        content {
          transport               = readiness_probe.value.transport
          port                    = readiness_probe.value.port
          path                    = readiness_probe.value.path
          interval_seconds        = readiness_probe.value.interval_seconds
          timeout                 = readiness_probe.value.timeout
          failure_count_threshold = readiness_probe.value.failure_count_threshold
        }
      }

      dynamic "liveness_probe" {
        for_each = var.probes.liveness == null ? [] : [var.probes.liveness]

        content {
          transport               = liveness_probe.value.transport
          port                    = liveness_probe.value.port
          path                    = liveness_probe.value.path
          interval_seconds        = liveness_probe.value.interval_seconds
          timeout                 = liveness_probe.value.timeout
          failure_count_threshold = liveness_probe.value.failure_count_threshold
        }
      }

      dynamic "env" {
        for_each = var.env

        content {
          name  = env.value.name
          value = env.value.value
        }
      }
    }
  }
}

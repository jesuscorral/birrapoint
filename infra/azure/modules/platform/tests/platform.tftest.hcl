# Plan-level tests of the platform module (FR-113): resource group, Log Analytics workspace and
# Container Apps environment. The provider is mocked:
#   terraform -chdir=infra/azure/modules/platform init -backend=false && terraform -chdir=infra/azure/modules/platform test

mock_provider "azurerm" {
  # Provider-side validation rejects the random strings mocks generate for resource ids.
  mock_resource "azurerm_log_analytics_workspace" {
    defaults = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000004/resourceGroups/birrapoint-prod-rg/providers/Microsoft.OperationalInsights/workspaces/birrapoint-prod-log"
    }
  }
}

variables {
  resource_group_name            = "birrapoint-prod-rg"
  location                       = "northeurope"
  log_analytics_workspace_name   = "birrapoint-prod-log"
  container_app_environment_name = "birrapoint-prod-cae"
  tags = {
    application = "birrapoint"
    managed-by  = "terraform"
  }
}

run "resources_take_the_given_names" {
  command = plan

  assert {
    condition     = azurerm_resource_group.main.name == "birrapoint-prod-rg" && azurerm_resource_group.main.location == "northeurope"
    error_message = "the resource group must take its name and region from the inputs"
  }
  assert {
    condition     = azurerm_log_analytics_workspace.main.name == "birrapoint-prod-log" && azurerm_container_app_environment.main.name == "birrapoint-prod-cae"
    error_message = "the workspace and the environment must take their names from the inputs"
  }
}

run "log_retention_is_thirty_days" {
  command = plan

  assert {
    condition     = azurerm_log_analytics_workspace.main.retention_in_days == 30 && azurerm_log_analytics_workspace.main.sku == "PerGB2018"
    error_message = "console logs and platform metrics are kept 30 days on the PerGB2018 SKU (FR-048)"
  }
}

run "environment_logs_to_the_workspace_in_the_same_group" {
  command = plan

  assert {
    condition     = azurerm_container_app_environment.main.resource_group_name == "birrapoint-prod-rg" && azurerm_log_analytics_workspace.main.resource_group_name == "birrapoint-prod-rg"
    error_message = "the workspace and the environment must live in the resource group"
  }
  assert {
    condition     = azurerm_container_app_environment.main.tags == var.tags && azurerm_resource_group.main.tags == var.tags && azurerm_log_analytics_workspace.main.tags == var.tags
    error_message = "tags must reach every resource"
  }
}

run "outputs_expose_what_other_modules_need" {
  command = apply

  assert {
    condition     = output.resource_group_name == "birrapoint-prod-rg" && output.location == "northeurope" && output.container_app_environment_id == azurerm_container_app_environment.main.id && output.default_domain == azurerm_container_app_environment.main.default_domain
    error_message = "the module must expose the group name, region, environment id and default domain"
  }
}

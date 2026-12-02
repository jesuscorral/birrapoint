output "resource_group_name" {
  description = "Resource group of the deployment."
  value       = azurerm_resource_group.main.name
}

output "location" {
  description = "Region of the resource group."
  value       = azurerm_resource_group.main.location
}

output "container_app_environment_id" {
  description = "Id of the Container Apps environment."
  value       = azurerm_container_app_environment.main.id
}

output "default_domain" {
  description = "Default domain of the Container Apps environment; every app's FQDN is <name>.<default_domain>."
  value       = azurerm_container_app_environment.main.default_domain
}

output "log_analytics_workspace_name" {
  description = "Log Analytics workspace name."
  value       = azurerm_log_analytics_workspace.main.name
}

output "container_app_environment_name" {
  description = "Container Apps environment name."
  value       = azurerm_container_app_environment.main.name
}

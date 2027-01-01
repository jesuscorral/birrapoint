output "web_url" {
  description = "Public URL of the BirraPoint PWA."
  value       = local.web_url
}

output "keycloak_url" {
  description = "Public URL of Keycloak (login flows; the admin console is disabled, admin work goes through the Admin REST API, see Docs/deployment/keycloak-admin.md)."
  value       = local.keycloak_url
}

output "api_internal_url" {
  description = "Internal-only URL of the API, reachable from inside the Container Apps environment."
  value       = local.api_internal_url
}

output "resource_group_name" {
  description = "Resource group holding every Azure resource of this deployment."
  value       = module.platform.resource_group_name
}

output "environment" {
  description = "Deployment environment (lower-cased) in every resource name, birrapoint-<environment>-<acronym>."
  value       = local.environment
}

output "key_vault_name" {
  description = "Key Vault holding every application secret (read by the apps through Dapr; infra/azure/scripts/teardown.ps1 purges it)."
  value       = module.key_vault.name
}

output "container_app_names" {
  description = "Container App name per component; used by the deploy workflow summary."
  value = {
    api      = module.api.name
    web      = module.web.name
    keycloak = module.keycloak.name
  }
}

output "neon_project_id" {
  description = "Neon project id (point-in-time restore is done against this project — see Docs/deployment/azure.md)."
  value       = module.neon.project_id
}

output "cloudamqp_instance_id" {
  description = "CloudAMQP instance id; infra/azure/scripts/teardown.ps1 deletes the instance by it."
  value       = module.cloudamqp.instance_id
}

output "keycloak_admin_password" {
  description = "Keycloak bootstrap admin password (user `admin`). Read with `terraform output -raw keycloak_admin_password`."
  value       = random_password.keycloak_admin.result
  sensitive   = true
}

output "name" {
  description = "Key Vault name (the Dapr component and the teardown script use it)."
  value       = azurerm_key_vault.main.name
}

output "secret_ids" {
  description = "Ids of the stored secrets; apps list them in wait_for so their first revision finds its secrets."
  value       = [for secret in azurerm_key_vault_secret.app : secret.id]
}

output "dapr_component_name" {
  description = "Name of the Dapr secret store component over the vault."
  value       = azurerm_container_app_environment_dapr_component.secret_store.name
}

output "keycloak_secret_env" {
  description = "Keycloak environment variable -> Key Vault secret mapping the image's entrypoint loads through Dapr."
  value       = local.keycloak_secret_env
}

output "secret_names" {
  description = "Names of the stored secrets (the SMTP password only when one is configured)."
  value       = sort(keys(azurerm_key_vault_secret.app))
}

output "dapr_component_scopes" {
  description = "Dapr app ids the secret store component is scoped to."
  value       = azurerm_container_app_environment_dapr_component.secret_store.scopes
}

output "secret_values" {
  description = "Value stored per secret name. Sensitive: exists so the environment root's tests can check each secret receives the right source; do not surface it in a root output."
  value       = { for name, secret in azurerm_key_vault_secret.app : name => secret.value }
  sensitive   = true
}

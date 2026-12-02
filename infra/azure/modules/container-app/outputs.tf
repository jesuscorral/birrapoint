output "name" {
  description = "Container App name."
  value       = azurerm_container_app.this.name
}

output "principal_id" {
  description = "Principal id of the app's system-assigned managed identity."
  value       = azurerm_container_app.this.identity[0].principal_id
}

output "container" {
  description = "The app's container as planned (image, probes, environment); read by the environment's wiring tests."
  value       = azurerm_container_app.this.template[0].container[0]
}

output "registry" {
  description = "The app's registry blocks as planned; read by the environment's wiring tests."
  value       = azurerm_container_app.this.registry
}

output "dapr" {
  description = "The app's Dapr sidecar blocks as planned (empty without a sidecar); read by the environment's wiring tests."
  value       = azurerm_container_app.this.dapr
}

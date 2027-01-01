variable "name" {
  description = "Key Vault name (birrapoint-<environment>-kv unless overridden; globally unique across Azure)."
  type        = string
}

variable "location" {
  description = "Azure region of the vault."
  type        = string
}

variable "resource_group_name" {
  description = "Resource group of the vault."
  type        = string
}

variable "tenant_id" {
  description = "Entra tenant that owns the vault."
  type        = string
}

variable "tags" {
  description = "Tags applied to the vault and its secrets."
  type        = map(string)
  default     = {}
}

variable "officer_principal_ids" {
  description = "Object ids of every identity that runs Terraform for this environment (the current one included); each gets Key Vault Secrets Officer on the vault."
  type        = list(string)
}

variable "container_app_environment_id" {
  description = "Container Apps environment the Dapr secret store component is created in."
  type        = string
}

variable "dapr_secret_store_name" {
  description = "Name of the Dapr secret store component the apps read their secrets from."
  type        = string
}

variable "dapr_app_ids" {
  description = "Dapr app ids of the apps that read secrets; the component is scoped to them."
  type = object({
    api      = string
    keycloak = string
  })
}

variable "app_principal_ids" {
  description = "Principal ids of the managed identities of the apps that read secrets; each is granted read access to exactly its secrets."
  type = object({
    api      = string
    keycloak = string
  })
}

variable "api_db_pooled" {
  description = "Npgsql connection string of the API through the pooler (secret ConnectionStrings--db)."
  type        = string
  sensitive   = true
}

variable "api_db_direct" {
  description = "Npgsql connection string of the API on the direct endpoint (secret ConnectionStrings--dbDirect)."
  type        = string
  sensitive   = true
}

variable "rabbitmq_url" {
  description = "Address of the message broker, with its credentials (secret ConnectionStrings--rabbitmq)."
  type        = string
  sensitive   = true
}

variable "api_admin_client_secret" {
  description = "Secret of the Keycloak admin client the API authenticates with (shared with Keycloak's realm import)."
  type        = string
  sensitive   = true
}

variable "keycloak_db_password" {
  description = "Password of Keycloak's database role."
  type        = string
  sensitive   = true
}

variable "keycloak_admin_password" {
  description = "Keycloak bootstrap admin password."
  type        = string
  sensitive   = true
}

variable "smtp_password" {
  description = "SMTP password or API key. Empty means no SMTP secret is stored (Key Vault rejects empty values)."
  type        = string
  default     = ""
  sensitive   = true
}

variable "stripe_secret_key" {
  description = "Stripe API secret key (stored as Stripe--SecretKey). Empty means no secret is stored and payments stay off."
  type        = string
  default     = ""
  sensitive   = true
}

variable "stripe_webhook_secret" {
  description = "Stripe webhook signing secret (stored as Stripe--WebhookSecret). Empty means no secret is stored and payments stay off."
  type        = string
  default     = ""
  sensitive   = true
}

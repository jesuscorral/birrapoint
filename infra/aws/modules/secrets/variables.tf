variable "name_prefix" {
  description = "Prefix of the Docker Hub secret and the IAM role names (birrapoint-<environment>, ADR-0021)."
  type        = string
}

variable "log_group_arns" {
  description = "ARN of each service's log group; the execution role may write only their log streams."
  type        = map(string)
}

variable "api_db_pooled" {
  description = "Npgsql connection string of the API through Neon's pooler (stored as ConnectionStrings--db)."
  type        = string
  sensitive   = true
}

variable "api_db_direct" {
  description = "Npgsql connection string of the API on the direct endpoint (stored as ConnectionStrings--dbDirect)."
  type        = string
  sensitive   = true
}

variable "rabbitmq_url" {
  description = "Address of the message broker, with its credentials (stored as ConnectionStrings--rabbitmq)."
  type        = string
  sensitive   = true
}

variable "api_admin_client_secret" {
  description = "Secret of the Keycloak admin client the API authenticates with (stored as Keycloak--AdminClientSecret)."
  type        = string
  sensitive   = true
}

variable "keycloak_db_password" {
  description = "Password of Keycloak's database role (stored as keycloak-db-password)."
  type        = string
  sensitive   = true
}

variable "keycloak_admin_password" {
  description = "Keycloak bootstrap admin password (stored as keycloak-bootstrap-admin-password)."
  type        = string
  sensitive   = true
}

variable "smtp_password" {
  description = "SMTP password or API key. Empty means no secret is stored (a relay without authentication)."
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

variable "dockerhub_username" {
  description = "Docker Hub username ECS pulls the images with."
  type        = string
}

variable "dockerhub_token" {
  description = "Docker Hub read-only access token matching dockerhub_username. Readable only by the ECS task execution role."
  type        = string
  sensitive   = true
}

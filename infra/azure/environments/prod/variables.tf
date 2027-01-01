variable "subscription_id" {
  description = "Azure subscription to deploy into. Null (default) uses ARM_SUBSCRIPTION_ID, or the az CLI's current subscription."
  type        = string
  default     = null
}

variable "location" {
  description = "Azure region for the resource group and Container Apps environment."
  type        = string
  default     = "northeurope"
}

variable "environment" {
  description = "Deployment environment; every resource is named birrapoint-<environment>-<resource acronym>, lower-cased (e.g. birrapoint-prod-rg). Letters and digits only."
  type        = string
  default     = "PROD"

  # At most 10 characters: the Key Vault name (birrapoint-<environment>-kv) is limited to 24.
  validation {
    condition     = can(regex("^[A-Za-z][A-Za-z0-9]{1,9}$", var.environment))
    error_message = "environment must be 2-10 letters or digits, starting with a letter (e.g. PROD, DEV, STAGING)."
  }
}

variable "key_vault_name" {
  description = "Overrides the Key Vault name (default birrapoint-<environment>-kv). Key Vault names are globally unique across Azure: set this only when the default is taken by another subscription."
  type        = string
  default     = null

  validation {
    condition     = var.key_vault_name == null || can(regex("^[a-zA-Z][a-zA-Z0-9-]{1,22}[a-zA-Z0-9]$", var.key_vault_name))
    error_message = "key_vault_name must be 3-24 letters, digits or hyphens, starting with a letter and not ending with a hyphen."
  }
}

variable "key_vault_secrets_officer_principal_ids" {
  description = "Object ids (ideally one Entra group) of every identity besides the current one that runs Terraform for this environment; they get Key Vault Secrets Officer on the vault so they can refresh and write its secrets."
  type        = list(string)
  default     = []
}

variable "dapr_secret_store_name" {
  description = "Name of the Dapr secret store component (Key Vault) the apps read their secrets from."
  type        = string
  default     = "secretstore"
}

# --- Images (Docker Hub, constitution v1.3.1) ---------------------------------------------------

# Terraform owns the running image (ADR-0022): changing a version here and applying rolls the
# Container App to a new revision. "latest" is the CI image docker.io/<ns>/birrapoint-<c>:latest;
# X.Y.Z is the release image docker.io/<ns>/birrapoint-<c>-release:X.Y.Z (release.yml, ADR-0019).

variable "image_namespace" {
  description = "Docker Hub user or organization that owns the birrapoint-* repositories."
  type        = string

  validation {
    condition     = upper(var.image_namespace) != "CHANGE-ME"
    error_message = "image_namespace is still the CHANGE-ME placeholder: set it in the environment's tfvars file."
  }

  validation {
    condition     = can(regex("^[a-z0-9][a-z0-9_.-]{1,254}$", var.image_namespace))
    error_message = "image_namespace must be a lowercase Docker Hub namespace."
  }
}

variable "release_version" {
  description = "Image version for all three components, always explicit: \"latest\" (CI images) or a release X.Y.Z. No default, so an apply never rolls to latest by accident."
  type        = string

  validation {
    condition     = var.release_version == "latest" || can(regex("^[0-9]+[.][0-9]+[.][0-9]+$", var.release_version))
    error_message = "release_version must be \"latest\" or X.Y.Z (e.g. 1.2.3)."
  }
}

variable "api_version" {
  description = "Overrides release_version for the API. Null uses release_version."
  type        = string
  default     = null

  validation {
    condition     = var.api_version == null || var.api_version == "latest" || can(regex("^[0-9]+[.][0-9]+[.][0-9]+$", var.api_version))
    error_message = "api_version must be \"latest\" or X.Y.Z."
  }
}

variable "web_version" {
  description = "Overrides release_version for the web app. Null uses release_version."
  type        = string
  default     = null

  validation {
    condition     = var.web_version == null || var.web_version == "latest" || can(regex("^[0-9]+[.][0-9]+[.][0-9]+$", var.web_version))
    error_message = "web_version must be \"latest\" or X.Y.Z."
  }
}

variable "keycloak_version" {
  description = "Overrides release_version for Keycloak. Null uses release_version."
  type        = string
  default     = null

  validation {
    condition     = var.keycloak_version == null || var.keycloak_version == "latest" || can(regex("^[0-9]+[.][0-9]+[.][0-9]+$", var.keycloak_version))
    error_message = "keycloak_version must be \"latest\" or X.Y.Z."
  }
}

variable "dockerhub_username" {
  description = "Docker Hub username used to pull the images (Container Apps registry credentials). Required: anonymous pulls share the platform's outbound IPs and hit Docker Hub rate limits."
  type        = string

  validation {
    condition     = trimspace(var.dockerhub_username) != ""
    error_message = "dockerhub_username is required (non-empty): the images are always pulled with Docker Hub credentials."
  }
}

variable "dockerhub_token" {
  description = "Docker Hub read-only access token (Public Repo Read-only is enough) matching dockerhub_username. Required. Stored as a Container App secret."
  type        = string
  sensitive   = true

  validation {
    condition     = trimspace(var.dockerhub_token) != ""
    error_message = "dockerhub_token is required (non-empty): create a read-only Docker Hub access token."
  }
}

# --- Neon (R-18) --------------------------------------------------------------------------------

variable "neon_region" {
  description = "Neon region for the project; pick the one closest to `location`."
  type        = string
  default     = "aws-eu-central-1"
}

variable "neon_org_id" {
  description = "Neon organization id to create the project in (an account identifier: never committed). Null or empty uses the API key's default organization; set TF_VAR_neon_org_id when the key spans several organizations."
  type        = string
  default     = null
}

variable "neon_history_retention_seconds" {
  description = "Point-in-time recovery window (FR-047). Neon's free plan caps it at 21600."
  type        = number
  default     = 21600
}

# --- Messaging (ADR-0059) ------------------------------------------------------------------------

variable "messaging_transport" {
  description = "Transport of the message bus, passed as Messaging__Transport__Type: RabbitMq (CloudAMQP) or Postgres (the database). Read Docs/deployment/azure.md, \"Message broker\", before changing it on a running deployment."
  type        = string
  default     = "RabbitMq"

  validation {
    condition     = contains(["RabbitMq", "Postgres"], var.messaging_transport)
    error_message = "messaging_transport must be RabbitMq or Postgres."
  }
}

variable "cloudamqp_plan" {
  description = "CloudAMQP plan of the broker; lemur is the free one. Moving between a shared plan (lemur, tiger) and a dedicated one replaces the instance and loses its messages."
  type        = string
  default     = "lemur"

  # Only the plans that run RabbitMQ: the others of CloudAMQP run LavinMQ, which nothing here is tested on.
  validation {
    condition     = can(regex("^(lemur|tiger|(squirrel|bunny|hare|rabbit|panda|ape|hippo|lion|rhino)-[135])$", var.cloudamqp_plan))
    error_message = "cloudamqp_plan must be a RabbitMQ plan of CloudAMQP (e.g. lemur, tiger, bunny-1)."
  }
}

variable "cloudamqp_region" {
  description = "Provider and region of the broker; pick the one closest to `location`: eu-west-1 (Ireland) is the AWS region next to North Europe. Shared plans exist only in some regions. A change replaces the instance and loses its messages."
  type        = string
  default     = "amazon-web-services::eu-west-1"

  validation {
    condition     = can(regex("^[a-z-]+::[a-z0-9-]+$", var.cloudamqp_region))
    error_message = "cloudamqp_region must be <provider>::<region> (e.g. amazon-web-services::eu-central-1)."
  }
}

variable "messaging_poll_interval" {
  description = "Poll interval of the messaging transport, used only with messaging_transport = Postgres. TimeSpan (hh:mm:ss) passed as Messaging__Transport__PollingInterval; default 10 minutes keeps Neon compute able to scale to zero (see Docs/deployment/azure.md, \"Neon compute budget\")."
  type        = string
  default     = "00:10:00"

  validation {
    condition     = can(regex("^([0-1][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9]$", var.messaging_poll_interval)) && var.messaging_poll_interval != "00:00:00"
    error_message = "messaging_poll_interval must be a TimeSpan hh:mm:ss between 00:00:01 and 23:59:59 (e.g. 00:10:00)."
  }
}

variable "messaging_outbox_query_delay" {
  description = "Delay between outbox delivery queries. TimeSpan (hh:mm:ss) passed as Messaging__Outbox__QueryDelay; default 10 minutes keeps Neon compute able to scale to zero (see Docs/deployment/azure.md, \"Neon compute budget\")."
  type        = string
  default     = "00:10:00"

  validation {
    condition     = can(regex("^([0-1][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9]$", var.messaging_outbox_query_delay)) && var.messaging_outbox_query_delay != "00:00:00"
    error_message = "messaging_outbox_query_delay must be a TimeSpan hh:mm:ss between 00:00:01 and 23:59:59 (e.g. 00:10:00)."
  }
}

variable "messaging_maintenance_interval" {
  description = "Transport maintenance interval, used only with messaging_transport = Postgres. TimeSpan (hh:mm:ss) passed as Messaging__Transport__MaintenanceInterval; default 10 minutes keeps Neon compute able to scale to zero (see Docs/deployment/azure.md, \"Neon compute budget\")."
  type        = string
  default     = "00:10:00"

  validation {
    condition     = can(regex("^([0-1][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9]$", var.messaging_maintenance_interval)) && var.messaging_maintenance_interval != "00:00:00"
    error_message = "messaging_maintenance_interval must be a TimeSpan hh:mm:ss between 00:00:01 and 23:59:59 (e.g. 00:10:00)."
  }
}

# --- SMTP relay (application emails, Keycloak password reset) ----------------------------------

variable "smtp_host" {
  description = "SMTP relay host used by both the API (MailKit) and Keycloak."
  type        = string
}

variable "smtp_port" {
  description = "SMTP relay port."
  type        = number
  default     = 587
}

variable "smtp_username" {
  description = "SMTP username. Empty disables SMTP authentication."
  type        = string
  default     = ""
}

variable "smtp_password" {
  description = "SMTP password or API key."
  type        = string
  default     = ""
  sensitive   = true
}

# --- Payments (FR-212, ADR-0052) ----------------------------------------------------------------
# Optional together: without them payments are off. Both rules sit on stripe_webhook_secret because
# two variables cannot validate each other (Terraform reports a cycle); neither prints a value.

variable "stripe_secret_key" {
  description = "Stripe API secret key. Set together with stripe_webhook_secret, or neither."
  type        = string
  default     = ""
  sensitive   = true
}

variable "stripe_webhook_secret" {
  description = "Stripe webhook signing secret. Set together with stripe_secret_key, or neither."
  type        = string
  default     = ""
  sensitive   = true

  validation {
    condition     = var.stripe_webhook_secret != "" || var.stripe_secret_key == ""
    error_message = "stripe_webhook_secret is missing: stripe_secret_key is set, and payments need both (or neither)."
  }

  validation {
    condition     = var.stripe_secret_key != "" || var.stripe_webhook_secret == ""
    error_message = "stripe_secret_key is missing: stripe_webhook_secret is set, and payments need both (or neither)."
  }
}

variable "smtp_use_starttls" {
  description = "Upgrade the SMTP connection with STARTTLS."
  type        = bool
  default     = true
}

variable "smtp_from_address" {
  description = "Sender address, verified with the SMTP provider (e.g. no-reply@example.com)."
  type        = string
}

# --- Sizing -------------------------------------------------------------------------------------

variable "web_min_replicas" {
  description = "Minimum frontend replicas. 0 allows scale-to-zero at the cost of a cold start."
  type        = number
  default     = 1
}

variable "tags" {
  description = "Tags applied to every Azure resource."
  type        = map(string)
  default = {
    application = "birrapoint"
    managed-by  = "terraform"
  }
}

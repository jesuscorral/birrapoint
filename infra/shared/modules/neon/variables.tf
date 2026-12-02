variable "project_name" {
  description = "Neon project name (birrapoint-<environment>-neon, ADR-0021)."
  type        = string
}

variable "region" {
  description = "Neon region for the project; pick the one closest to the application."
  type        = string
}

variable "history_retention_seconds" {
  description = "Point-in-time recovery window (FR-047). Neon's free plan caps it at 21600."
  type        = number
}

variable "org_id" {
  description = "Neon organization id to create the project in (an account identifier: never committed). Null or empty uses the API key's default organization."
  type        = string
  default     = null
}

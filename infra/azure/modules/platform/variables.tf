variable "resource_group_name" {
  description = "Resource group holding every Azure resource of the deployment (birrapoint-<environment>-rg)."
  type        = string
}

variable "location" {
  description = "Azure region for the resource group and the Container Apps environment."
  type        = string
}

variable "log_analytics_workspace_name" {
  description = "Log Analytics workspace name (birrapoint-<environment>-log)."
  type        = string
}

variable "container_app_environment_name" {
  description = "Container Apps environment name (birrapoint-<environment>-cae)."
  type        = string
}

variable "tags" {
  description = "Tags applied to every resource."
  type        = map(string)
  default     = {}
}

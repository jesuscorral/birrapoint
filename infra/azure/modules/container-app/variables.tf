variable "name" {
  description = "Container App name (birrapoint-<environment>-<acronym>, ADR-0021)."
  type        = string
}

variable "container_app_environment_id" {
  description = "Id of the Container Apps environment that hosts the app."
  type        = string
}

variable "resource_group_name" {
  description = "Resource group of the app."
  type        = string
}

variable "tags" {
  description = "Tags applied to the app."
  type        = map(string)
  default     = {}
}

variable "registry_server" {
  description = "Container registry the image is pulled from."
  type        = string
  default     = "docker.io"
}

variable "registry_username" {
  description = "Registry user used to pull the image (always required: anonymous pulls hit rate limits)."
  type        = string
}

variable "registry_password" {
  description = "Registry access token matching registry_username. Stored as a Container App secret."
  type        = string
  sensitive   = true
}

variable "container_name" {
  description = "Name of the app's single container."
  type        = string
}

variable "image" {
  description = "Full image reference, rendered by the caller (docker.io/<namespace>/birrapoint-<component>[-release]:<tag>)."
  type        = string
}

variable "cpu" {
  description = "CPU cores of the container."
  type        = number
}

variable "memory" {
  description = "Memory of the container (for example 1Gi)."
  type        = string
}

variable "min_replicas" {
  description = "Minimum replicas; 0 allows scale-to-zero."
  type        = number
}

variable "max_replicas" {
  description = "Maximum replicas."
  type        = number
}

variable "dapr" {
  description = "Dapr sidecar settings; null means no sidecar."
  type = object({
    app_id = string
  })
  default = null
}

variable "ingress" {
  description = "Ingress settings; null means no ingress."
  type = object({
    external_enabled = bool
    target_port      = number
    transport        = optional(string, "auto")
  })
  default = null
}

variable "probes" {
  description = "Startup, readiness and liveness probes; each is optional and so is each of its fields (a field that is not given is not sent)."
  type = object({
    startup = optional(object({
      transport               = string
      port                    = number
      path                    = string
      interval_seconds        = optional(number)
      timeout                 = optional(number)
      failure_count_threshold = optional(number)
    }))
    readiness = optional(object({
      transport               = string
      port                    = number
      path                    = string
      interval_seconds        = optional(number)
      timeout                 = optional(number)
      failure_count_threshold = optional(number)
    }))
    liveness = optional(object({
      transport               = string
      port                    = number
      path                    = string
      interval_seconds        = optional(number)
      timeout                 = optional(number)
      failure_count_threshold = optional(number)
    }))
  })
  default = {}
}

variable "env" {
  description = "Environment variables of the container, rendered in this order."
  type = list(object({
    name  = string
    value = string
  }))
  default = []
}

variable "wait_for" {
  description = "Ids of resources of other modules that must exist before this app (ordering only: it changes no attribute)."
  type        = list(string)
  default     = []
}

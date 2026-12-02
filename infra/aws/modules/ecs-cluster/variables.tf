variable "name" {
  description = "Cluster name (birrapoint-<environment>-ecs, ADR-0021)."
  type        = string
}

variable "environment" {
  description = "Lower-cased environment; part of the log group names (/birrapoint/<environment>/<service>)."
  type        = string
}

variable "vpc_id" {
  description = "Id of the VPC the Cloud Map namespace is attached to."
  type        = string
}

variable "namespace_name" {
  description = "Name of the Cloud Map private DNS namespace (birrapoint-<environment>.local)."
  type        = string
}

variable "services" {
  description = "Services that get a log group (api, web, keycloak)."
  type        = list(string)
}

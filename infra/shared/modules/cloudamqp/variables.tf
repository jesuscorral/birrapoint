variable "name" {
  description = "CloudAMQP instance name (ADR-0021). Both clouds share the account, so the names must differ."
  type        = string
}

variable "plan" {
  description = "CloudAMQP plan. Moving between a shared and a dedicated plan replaces the instance and loses its messages."
  type        = string
}

variable "region" {
  description = "Provider and region of the instance, for example amazon-web-services::eu-central-1. A change replaces the instance and loses its messages."
  type        = string
}

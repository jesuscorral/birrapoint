variable "name_prefix" {
  description = "Prefix of the response headers policy name (birrapoint-<environment>)."
  type        = string
}

variable "web_comment" {
  description = "Comment (and Name tag) of the web distribution (birrapoint-<environment>-web)."
  type        = string
}

variable "keycloak_comment" {
  description = "Comment (and Name tag) of the Keycloak distribution (birrapoint-<environment>-kc)."
  type        = string
}

variable "alb_dns_name" {
  description = "DNS name of the ALB, the origin of both distributions."
  type        = string
}

variable "origin_verify_header" {
  description = "Name of the header the distributions send so the ALB forwards their requests."
  type        = string
}

variable "origin_verify_secrets" {
  description = "Secret value of the origin header per distribution (keys web and keycloak); the ALB rule of the same app requires it."
  type        = map(string)
  sensitive   = true
}

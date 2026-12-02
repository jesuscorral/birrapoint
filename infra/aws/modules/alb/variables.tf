variable "name" {
  description = "ALB name (birrapoint-<environment>-alb, ADR-0021; at most 32 characters)."
  type        = string
}

variable "name_prefix" {
  description = "Prefix of the target group names (birrapoint-<environment>)."
  type        = string
}

variable "vpc_id" {
  description = "Id of the VPC the target groups live in."
  type        = string
}

variable "subnet_ids" {
  description = "Public subnets the ALB is placed in."
  type        = list(string)
}

variable "security_group_id" {
  description = "Security group of the ALB (only CloudFront may reach it)."
  type        = string
}

variable "origin_verify_secrets" {
  description = "Secret X-Origin-Verify value per forwarded app (keys web and keycloak): a rule forwards a request only when it carries its app's value, which the matching CloudFront distribution adds."
  type        = map(string)
  sensitive   = true
}

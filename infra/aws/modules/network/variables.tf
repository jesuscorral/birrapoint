variable "name_prefix" {
  description = "Prefix of the security group and subnet names (birrapoint-<environment>, ADR-0021)."
  type        = string
}

variable "vpc_name" {
  description = "Name tag of the VPC (birrapoint-<environment>-vpc)."
  type        = string
}

variable "igw_name" {
  description = "Name tag of the internet gateway (birrapoint-<environment>-igw)."
  type        = string
}

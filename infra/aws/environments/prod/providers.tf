provider "aws" {
  region = var.region

  default_tags {
    tags = local.default_tags
  }
}

# Authenticates with the NEON_API_KEY environment variable (never a Terraform variable, so it
# cannot end up in a tfvars file).
provider "neon" {}

# Authenticates with the CLOUDAMQP_APIKEY environment variable, for the same reason.
provider "cloudamqp" {}

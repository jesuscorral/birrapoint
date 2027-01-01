provider "azurerm" {
  features {
    # Purge instead of the 14-day soft-delete, so a teardown (infra/azure/scripts/teardown.ps1) followed by a
    # fresh deploy never collides with a soft-deleted workspace of the same name.
    log_analytics_workspace {
      permanently_delete_on_destroy = true
    }
    # Same for Key Vault, whose name is globally unique: purged on destroy so a redeploy
    # can recreate it. infra/azure/scripts/teardown.ps1 also purges it after a direct resource-group delete.
    key_vault {
      purge_soft_delete_on_destroy    = true
      recover_soft_deleted_key_vaults = false
    }
  }
  # Null falls back to the ARM_SUBSCRIPTION_ID environment variable, then to the az CLI default.
  subscription_id = var.subscription_id
}

# Authenticates with the NEON_API_KEY environment variable (never a Terraform variable, so it
# cannot end up in a tfvars file).
provider "neon" {}

# Authenticates with the CLOUDAMQP_APIKEY environment variable, for the same reason.
provider "cloudamqp" {}

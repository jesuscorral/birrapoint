# Plan equivalence fixture (FR-116, SC-035): every optional input is set so every conditional resource
# is planned, with release images, mocked providers and one plan run. `terraform test -verbose` prints
# the plan, which specs/109-infra-layout/scripts/compare-plans.mjs normalizes and compares across layouts.
mock_provider "azurerm" {
  # Provider-side validation rejects the random strings mocks generate for UUID attributes.
  mock_data "azurerm_client_config" {
    defaults = {
      tenant_id       = "00000000-0000-0000-0000-000000000001"
      object_id       = "00000000-0000-0000-0000-000000000002"
      client_id       = "00000000-0000-0000-0000-000000000003"
      subscription_id = "00000000-0000-0000-0000-000000000004"
    }
  }

  mock_resource "azurerm_container_app" {
    defaults = {
      identity = [{
        type         = "SystemAssigned"
        principal_id = "00000000-0000-0000-0000-000000000005"
        tenant_id    = "00000000-0000-0000-0000-000000000001"
      }]
    }
  }
}
mock_provider "neon" {}
mock_provider "cloudamqp" {}
mock_provider "random" {}
mock_provider "time" {}

variables {
  image_namespace    = "acme"
  smtp_host          = "smtp.example.com"
  smtp_from_address  = "no-reply@example.com"
  smtp_username      = "apikey"
  smtp_password      = "not-a-real-password"
  dockerhub_username = "hubuser"
  dockerhub_token    = "dckr_pat_fake"
  environment        = "PROD"
  release_version    = "1.2.3"
  neon_org_id        = "org-equivalence-1"
}

run "equivalence" {
  command = plan
}

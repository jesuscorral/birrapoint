# Plan-level tests of the key-vault module (FR-113, ADR-0021): vault, officer access, application
# secrets, least-privilege grants per app and the Dapr secret store component. The provider is mocked:
#   terraform -chdir=infra/azure/modules/key-vault init -backend=false && terraform -chdir=infra/azure/modules/key-vault test

mock_provider "azurerm" {}
mock_provider "time" {}

variables {
  name                         = "birrapoint-prod-kv"
  location                     = "northeurope"
  resource_group_name          = "birrapoint-prod-rg"
  tenant_id                    = "00000000-0000-0000-0000-000000000001"
  officer_principal_ids        = ["00000000-0000-0000-0000-000000000002"]
  container_app_environment_id = "/subscriptions/00000000-0000-0000-0000-000000000004/resourceGroups/birrapoint-prod-rg/providers/Microsoft.App/managedEnvironments/birrapoint-prod-cae"
  dapr_secret_store_name       = "secretstore"
  dapr_app_ids = {
    api      = "birrapoint-prod-api"
    keycloak = "birrapoint-prod-kc"
  }
  app_principal_ids = {
    api      = "00000000-0000-0000-0000-000000000005"
    keycloak = "00000000-0000-0000-0000-000000000006"
  }
  api_db_pooled           = "Host=pooler;Database=birrapoint"
  api_db_direct           = "Host=direct;Database=birrapoint"
  rabbitmq_url            = "amqps://broker"
  api_admin_client_secret = "api-admin-secret"
  keycloak_db_password    = "keycloak-db-secret"
  keycloak_admin_password = "keycloak-admin-secret"
  smtp_password           = "not-a-real-password"
  tags = {
    application = "birrapoint"
  }
}

run "vault_name_is_the_given_one" {
  command = plan

  variables {
    name = "birrapoint-prod-kv-x7"
  }

  assert {
    condition     = azurerm_key_vault.main.name == "birrapoint-prod-kv-x7"
    error_message = "the vault must take the given name (the root applies the key_vault_name override)"
  }
}

run "vault_uses_rbac_and_can_be_purged" {
  command = plan

  assert {
    condition     = azurerm_key_vault.main.rbac_authorization_enabled && !azurerm_key_vault.main.purge_protection_enabled && azurerm_key_vault.main.soft_delete_retention_days == 7 && azurerm_key_vault.main.sku_name == "standard"
    error_message = "the vault must use Azure RBAC, no purge protection and 7 days of retention so teardown can purge it"
  }
}

run "no_deploy_client_secret_in_key_vault" {
  command = plan

  assert {
    condition     = !contains(keys(azurerm_key_vault_secret.app), "keycloak-deploy-client-secret")
    error_message = "the birrapoint-deploy client is removed: its secret must not be stored"
  }
  assert {
    condition     = !contains(values(local.keycloak_secret_env), "keycloak-deploy-client-secret")
    error_message = "Keycloak must not be told to load a deploy client secret"
  }
}

run "secret_set_with_smtp_password" {
  command = plan

  assert {
    condition     = toset(keys(azurerm_key_vault_secret.app)) == toset(["ConnectionStrings--db", "ConnectionStrings--dbDirect", "ConnectionStrings--rabbitmq", "Keycloak--AdminClientSecret", "keycloak-db-password", "keycloak-bootstrap-admin-password", "Smtp--Password"])
    error_message = "with an SMTP password the vault must hold the seven application secrets"
  }
}

run "secret_set_without_smtp_password" {
  command = plan

  variables {
    smtp_password = ""
  }

  assert {
    condition     = toset(keys(azurerm_key_vault_secret.app)) == toset(["ConnectionStrings--db", "ConnectionStrings--dbDirect", "ConnectionStrings--rabbitmq", "Keycloak--AdminClientSecret", "keycloak-db-password", "keycloak-bootstrap-admin-password"])
    error_message = "Key Vault rejects empty values: the SMTP secret must not exist without a password"
  }
  assert {
    condition     = !contains(keys(local.keycloak_secret_env), "SMTP_PASSWORD") && !contains(keys(azurerm_role_assignment.app_key_vault_secrets_user), "api/Smtp--Password") && !contains(keys(azurerm_role_assignment.app_key_vault_secrets_user), "keycloak/Smtp--Password")
    error_message = "without an SMTP password neither Keycloak's mapping nor any grant may mention it"
  }
}

run "officers_include_every_given_identity" {
  command = plan

  variables {
    officer_principal_ids = ["00000000-0000-0000-0000-000000000002", "00000000-0000-0000-0000-000000000007"]
  }

  assert {
    condition     = toset(keys(azurerm_role_assignment.key_vault_secrets_officer)) == toset(["00000000-0000-0000-0000-000000000002", "00000000-0000-0000-0000-000000000007"]) && alltrue([for a in azurerm_role_assignment.key_vault_secrets_officer : a.role_definition_name == "Key Vault Secrets Officer"])
    error_message = "every operator identity must get Key Vault Secrets Officer on the vault"
  }
}

run "each_app_reads_only_its_own_secrets" {
  command = plan

  assert {
    condition     = toset([for k, g in azurerm_role_assignment.app_key_vault_secrets_user : k if startswith(k, "api/")]) == toset(["api/ConnectionStrings--db", "api/ConnectionStrings--dbDirect", "api/ConnectionStrings--rabbitmq", "api/Keycloak--AdminClientSecret", "api/Smtp--Password"])
    error_message = "the API must be granted exactly its connection strings, the admin client secret and the SMTP password"
  }
  assert {
    condition     = toset([for k, g in azurerm_role_assignment.app_key_vault_secrets_user : k if startswith(k, "keycloak/")]) == toset(["keycloak/keycloak-db-password", "keycloak/keycloak-bootstrap-admin-password", "keycloak/Keycloak--AdminClientSecret", "keycloak/Smtp--Password"])
    error_message = "Keycloak must be granted exactly the secrets its DAPR_SECRETS mapping loads"
  }
  assert {
    condition     = alltrue([for g in azurerm_role_assignment.app_key_vault_secrets_user : g.role_definition_name == "Key Vault Secrets User" && g.principal_type == "ServicePrincipal"])
    error_message = "grants must be the read-only Key Vault Secrets User role for service principals"
  }
}

run "grants_use_the_principal_of_the_right_app" {
  command = plan

  assert {
    condition     = azurerm_role_assignment.app_key_vault_secrets_user["api/ConnectionStrings--db"].principal_id == "00000000-0000-0000-0000-000000000005" && azurerm_role_assignment.app_key_vault_secrets_user["keycloak/keycloak-db-password"].principal_id == "00000000-0000-0000-0000-000000000006"
    error_message = "each grant must use the managed identity of the app it is for"
  }
}

run "keycloak_secret_environment_mapping" {
  command = plan

  assert {
    condition     = output.keycloak_secret_env == { KC_DB_PASSWORD = "keycloak-db-password", KC_BOOTSTRAP_ADMIN_PASSWORD = "keycloak-bootstrap-admin-password", API_ADMIN_CLIENT_SECRET = "Keycloak--AdminClientSecret", SMTP_PASSWORD = "Smtp--Password" }
    error_message = "the module must expose the environment variable to secret mapping the Keycloak image loads"
  }
}

run "propagation_waits_have_the_documented_length" {
  command = plan

  assert {
    condition     = time_sleep.key_vault_rbac_propagation.create_duration == "90s" && time_sleep.app_rbac_propagation.create_duration == "120s"
    error_message = "role assignments need 90 s (officers) and 120 s (apps) to reach the data plane"
  }
}

run "dapr_component_is_scoped_to_the_apps_that_read_secrets" {
  command = plan

  assert {
    condition     = azurerm_container_app_environment_dapr_component.secret_store.name == "secretstore" && azurerm_container_app_environment_dapr_component.secret_store.component_type == "secretstores.azure.keyvault" && azurerm_container_app_environment_dapr_component.secret_store.version == "v1"
    error_message = "the Dapr component must be the Key Vault secret store"
  }
  assert {
    condition     = toset(azurerm_container_app_environment_dapr_component.secret_store.scopes) == toset(["birrapoint-prod-api", "birrapoint-prod-kc"])
    error_message = "the secret store must be scoped to the API and Keycloak Dapr app ids"
  }
  assert {
    condition     = one([for m in azurerm_container_app_environment_dapr_component.secret_store.metadata : m.value if m.name == "vaultName"]) == "birrapoint-prod-kv" && !contains([for m in azurerm_container_app_environment_dapr_component.secret_store.metadata : m.name], "azureClientId")
    error_message = "the component must name the vault and carry no client id (the sidecar uses the app's own identity)"
  }
}

run "dapr_component_name_is_configurable" {
  command = plan

  variables {
    dapr_secret_store_name = "vaultstore"
  }

  assert {
    condition     = azurerm_container_app_environment_dapr_component.secret_store.name == "vaultstore"
    error_message = "dapr_secret_store_name must name the component"
  }
}

run "each_secret_holds_its_own_value" {
  command = plan

  assert {
    condition     = azurerm_key_vault_secret.app["ConnectionStrings--db"].value == "Host=pooler;Database=birrapoint" && azurerm_key_vault_secret.app["ConnectionStrings--dbDirect"].value == "Host=direct;Database=birrapoint" && azurerm_key_vault_secret.app["ConnectionStrings--rabbitmq"].value == "amqps://broker"
    error_message = "the pooled and direct connection strings must not be swapped"
  }
  assert {
    condition     = azurerm_key_vault_secret.app["Keycloak--AdminClientSecret"].value == "api-admin-secret" && azurerm_key_vault_secret.app["keycloak-db-password"].value == "keycloak-db-secret" && azurerm_key_vault_secret.app["keycloak-bootstrap-admin-password"].value == "keycloak-admin-secret" && azurerm_key_vault_secret.app["Smtp--Password"].value == "not-a-real-password"
    error_message = "each secret must hold the value its name says"
  }
}

# US53, FR-212: the payment secrets are optional, and only the API reads them.
run "stripe_secrets_are_stored_and_readable_only_by_the_api" {
  command = plan

  variables {
    stripe_secret_key     = "not-a-real-key"
    stripe_webhook_secret = "not-a-real-webhook-secret"
  }

  assert {
    condition     = azurerm_key_vault_secret.app["Stripe--SecretKey"].value == "not-a-real-key" && azurerm_key_vault_secret.app["Stripe--WebhookSecret"].value == "not-a-real-webhook-secret"
    error_message = "each payment secret must be stored under its name with its own value"
  }
  assert {
    condition     = toset([for k, g in azurerm_role_assignment.app_key_vault_secrets_user : k if startswith(k, "api/")]) == toset(["api/ConnectionStrings--db", "api/ConnectionStrings--dbDirect", "api/ConnectionStrings--rabbitmq", "api/Keycloak--AdminClientSecret", "api/Smtp--Password", "api/Stripe--SecretKey", "api/Stripe--WebhookSecret"])
    error_message = "the API must be granted the payment secrets"
  }
  assert {
    condition     = length([for k, g in azurerm_role_assignment.app_key_vault_secrets_user : k if startswith(k, "keycloak/Stripe")]) == 0 && !anytrue([for name in values(local.keycloak_secret_env) : startswith(name, "Stripe")])
    error_message = "Keycloak must neither be granted nor load a payment secret"
  }
}

run "no_stripe_secrets_by_default" {
  command = plan

  assert {
    condition     = !contains(keys(azurerm_key_vault_secret.app), "Stripe--SecretKey") && !contains(keys(azurerm_key_vault_secret.app), "Stripe--WebhookSecret")
    error_message = "Key Vault rejects empty values: without payment keys no payment secret may exist"
  }
  assert {
    condition     = length([for k, g in azurerm_role_assignment.app_key_vault_secrets_user : k if strcontains(k, "Stripe")]) == 0
    error_message = "without payment keys no grant may mention them"
  }
}

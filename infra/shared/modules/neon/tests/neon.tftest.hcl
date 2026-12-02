# Plan/apply-level tests of the shared Neon module (FR-113): project settings, the Keycloak role
# and database, and the connection strings handed to the environment root. The provider is mocked:
#   terraform -chdir=infra/shared/modules/neon init -backend=false && terraform -chdir=infra/shared/modules/neon test

mock_provider "neon" {
  mock_resource "neon_project" {
    defaults = {
      id                   = "mock-project-1"
      default_branch_id    = "br-mock-1"
      database_host        = "ep-mock-1.eu-central-1.aws.neon.tech"
      database_host_pooler = "ep-mock-1-pooler.eu-central-1.aws.neon.tech"
      database_name        = "birrapoint"
      database_user        = "birrapoint"
      database_password    = "mock-api-password"
    }
  }

  mock_resource "neon_role" {
    defaults = {
      password = "mock-keycloak-password"
    }
  }
}

variables {
  project_name              = "birrapoint-prod-neon"
  region                    = "aws-eu-central-1"
  history_retention_seconds = 21600
}

run "project_settings_come_from_the_inputs" {
  command = plan

  assert {
    condition     = neon_project.main.name == "birrapoint-prod-neon" && neon_project.main.region_id == "aws-eu-central-1" && neon_project.main.history_retention_seconds == 21600
    error_message = "the project must take its name, region and point-in-time recovery window from the inputs"
  }
  assert {
    condition     = neon_project.main.pg_version == 16 && neon_project.main.primary_compute[0].autoscaling_limit_min_cu == 0.25
    error_message = "the project must run Postgres 16 with the 0.25 CU compute floor (Neon compute budget)"
  }
}

run "default_branch_holds_the_api_database" {
  command = plan

  assert {
    condition     = neon_project.main.branch[0].name == "main" && neon_project.main.branch[0].database_name == "birrapoint" && neon_project.main.branch[0].role_name == "birrapoint"
    error_message = "the default branch must hold the birrapoint database owned by the birrapoint role"
  }
}

run "keycloak_role_and_database_names" {
  command = plan

  assert {
    condition     = neon_role.keycloak.name == "keycloak" && neon_database.keycloak.name == "keycloak" && neon_database.keycloak.owner_name == "keycloak"
    error_message = "Keycloak must get its own role and database, both named keycloak"
  }
}

run "empty_neon_org_id_means_the_api_key_default" {
  command = plan

  variables {
    org_id = ""
  }

  assert {
    condition     = local.org_id == null && neon_project.main.org_id == null
    error_message = "TF_VAR_neon_org_id empty must become null (the API key's default organization)"
  }
}

run "null_neon_org_id_means_the_api_key_default" {
  command = plan

  variables {
    org_id = null
  }

  assert {
    condition     = neon_project.main.org_id == null
    error_message = "a null org_id must leave the project's organization to the API key"
  }
}

run "neon_org_id_is_used_when_set" {
  command = plan

  variables {
    org_id = "org-test-1"
  }

  assert {
    condition     = local.org_id == "org-test-1" && neon_project.main.org_id == "org-test-1"
    error_message = "a set neon_org_id must be passed to the project"
  }
}

run "connection_strings_use_the_right_endpoints" {
  command = apply

  assert {
    condition     = output.api_db_pooled == "Host=ep-mock-1-pooler.eu-central-1.aws.neon.tech;Database=birrapoint;Username=birrapoint;Password=mock-api-password;SSL Mode=VerifyFull"
    error_message = "runtime traffic must use the pooled endpoint in Npgsql format"
  }
  assert {
    condition     = output.api_db_direct == "Host=ep-mock-1.eu-central-1.aws.neon.tech;Database=birrapoint;Username=birrapoint;Password=mock-api-password;SSL Mode=VerifyFull"
    error_message = "EF migrations must use the direct endpoint (their advisory lock is session-scoped)"
  }
  assert {
    condition     = output.keycloak_jdbc_url == "jdbc:postgresql://ep-mock-1.eu-central-1.aws.neon.tech/keycloak?sslmode=require"
    error_message = "Keycloak needs the direct endpoint in JDBC format"
  }
}

run "role_outputs_for_keycloak" {
  command = apply

  assert {
    condition     = output.keycloak_role_name == "keycloak" && output.keycloak_role_password == "mock-keycloak-password" && output.project_id == "mock-project-1"
    error_message = "the module must expose the Keycloak role name and password and the project id"
  }
}

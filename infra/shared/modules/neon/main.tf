# Production PostgreSQL on Neon (R-18/FR-047), shared by both clouds: one project, its default
# branch holding two databases - `birrapoint` (the API) and `keycloak` (R-19) - each owned by its
# own role.

locals {
  # TF_VAR_neon_org_id="" (an unset GitHub variable) means "the API key's default organization".
  org_id = var.org_id == "" ? null : var.org_id
}

resource "neon_project" "main" {
  name                      = var.project_name
  region_id                 = var.region
  pg_version                = 16
  org_id                    = local.org_id
  history_retention_seconds = var.history_retention_seconds

  # Explicit smallest compute floor (0.25 CU): the compute budget estimate in the deployment docs
  # assumes it. Neon autoscaling may still scale up under load; scale-to-zero stays at the plan
  # default (5 min).
  primary_compute {
    autoscaling_limit_min_cu = 0.25
  }

  branch {
    name          = "main"
    database_name = "birrapoint"
    role_name     = "birrapoint"
  }
}

resource "neon_role" "keycloak" {
  project_id = neon_project.main.id
  branch_id  = neon_project.main.default_branch_id
  name       = "keycloak"
}

resource "neon_database" "keycloak" {
  project_id = neon_project.main.id
  branch_id  = neon_project.main.default_branch_id
  name       = "keycloak"
  owner_name = neon_role.keycloak.name
}

locals {
  neon_direct_host = neon_project.main.database_host
  neon_pooled_host = neon_project.main.database_host_pooler

  # Npgsql format. Runtime traffic goes through Neon's PgBouncer (transaction pooling); EF
  # migrations use the direct endpoint because their advisory lock is session-scoped.
  api_db_pooled = join(";", [
    "Host=${local.neon_pooled_host}",
    "Database=${neon_project.main.database_name}",
    "Username=${neon_project.main.database_user}",
    "Password=${neon_project.main.database_password}",
    "SSL Mode=VerifyFull",
  ])
  api_db_direct = join(";", [
    "Host=${local.neon_direct_host}",
    "Database=${neon_project.main.database_name}",
    "Username=${neon_project.main.database_user}",
    "Password=${neon_project.main.database_password}",
    "SSL Mode=VerifyFull",
  ])

  # Keycloak (Hibernate + server-side prepared statements) needs the direct endpoint.
  keycloak_jdbc_url = "jdbc:postgresql://${local.neon_direct_host}/${neon_database.keycloak.name}?sslmode=require"
}

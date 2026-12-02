output "project_id" {
  description = "Neon project id (point-in-time restore is done against this project)."
  value       = neon_project.main.id
}

output "project_name" {
  description = "Neon project name."
  value       = neon_project.main.name
}

output "api_db_pooled" {
  description = "Npgsql connection string of the API through Neon's pooler (runtime traffic)."
  value       = local.api_db_pooled
  sensitive   = true
}

output "api_db_direct" {
  description = "Npgsql connection string of the API on the direct endpoint (EF migrations)."
  value       = local.api_db_direct
  sensitive   = true
}

output "keycloak_jdbc_url" {
  description = "JDBC URL of the Keycloak database on the direct endpoint."
  value       = local.keycloak_jdbc_url
}

output "keycloak_role_name" {
  description = "Owner role of the Keycloak database."
  value       = neon_role.keycloak.name
}

output "keycloak_role_password" {
  description = "Password of the Keycloak database role."
  value       = neon_role.keycloak.password
  sensitive   = true
}

output "org_id" {
  description = "Organization the project is created in (null means the API key's default organization)."
  value       = neon_project.main.org_id
}

output "web_url" {
  description = "Public URL of the BirraPoint PWA (CloudFront)."
  value       = local.web_url
}

output "keycloak_url" {
  description = "Public URL of Keycloak (login flows; the admin console is disabled, admin work goes through the Admin REST API, see Docs/deployment/keycloak-admin.md)."
  value       = local.keycloak_url
}

output "environment" {
  description = "Deployment environment (lower-cased) in every resource name, birrapoint-<environment>-<acronym>."
  value       = local.environment
}

output "region" {
  description = "AWS region of the deployment."
  value       = var.region
}

output "ecs_cluster_name" {
  description = "ECS cluster; used by the deploy workflow's `aws ecs wait services-stable`."
  value       = module.ecs_cluster.name
}

output "ecs_service_names" {
  description = "ECS service name per component; used by the deploy workflow summary and health gate."
  value = {
    api      = module.api.name
    web      = module.web.name
    keycloak = module.keycloak.name
  }
}

output "ecs_task_definition_arns" {
  description = "Task definition ARN each ECS service runs after this apply; the deploy workflow's health gate (ecs-health.sh) fails when a service's PRIMARY deployment is another one (circuit-breaker rollback)."
  value = {
    api      = module.api.service.task_definition
    web      = module.web.service.task_definition
    keycloak = module.keycloak.service.task_definition
  }
}

output "neon_project_id" {
  description = "Neon project id (point-in-time restore is done against this project — see Docs/deployment/aws.md)."
  value       = module.neon.project_id
}

output "cloudamqp_instance_id" {
  description = "CloudAMQP instance id; infra/aws/scripts/teardown.ps1 deletes the instance by it."
  value       = module.cloudamqp.instance_id
}

output "keycloak_admin_password" {
  description = "Keycloak bootstrap admin password (user `admin`). Read with `terraform output -raw keycloak_admin_password`."
  value       = random_password.keycloak_admin.result
  sensitive   = true
}

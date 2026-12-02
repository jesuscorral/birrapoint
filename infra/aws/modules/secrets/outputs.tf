output "execution_role_arn" {
  description = "ARN of the ECS task execution role (log streams and the Docker Hub credentials)."
  value       = aws_iam_role.execution.arn
}

output "task_role_arns" {
  description = "ARN of the task role per service that reads secrets (keys api and keycloak; the web has none)."
  value       = { for service, role in aws_iam_role.task : service => role.arn }
}

output "dockerhub_secret_arn" {
  description = "ARN of the Docker Hub credentials secret, the repositoryCredentials of every Docker Hub container."
  value       = aws_secretsmanager_secret.dockerhub.arn
}

output "keycloak_secret_env" {
  description = "Keycloak environment variable -> secret name mapping the image's entrypoint loads through Dapr."
  value       = local.keycloak_secret_env
}

output "secret_names" {
  description = "Names of the stored application secrets (the SMTP password only when one is configured)."
  value       = sort(keys(aws_secretsmanager_secret.app))
}

# The three outputs below carry no data a caller needs: ECS services list them in wait_for so their
# first task finds its secrets and may read them (ADR-0046). Each service gets only what it used to
# depend on.
output "secret_version_ids" {
  description = "Ids of the stored secret versions; services that read secrets list them in wait_for."
  value       = [for version in aws_secretsmanager_secret_version.app : version.id]
}

output "task_policy_ids" {
  description = "Ids of the task role policies (read-own-secrets); services that read secrets list them in wait_for."
  value       = [for policy in aws_iam_role_policy.task_secrets : policy.id]
}

output "execution_policy_id" {
  description = "Id of the execution role policy (log streams and Docker Hub credentials); every service lists it in wait_for."
  value       = aws_iam_role_policy.execution.id
}

output "secret_values" {
  description = "Value stored per secret name. Sensitive: exists so the environment root's tests can check each secret receives the right source; do not surface it in a root output."
  value       = { for name, version in aws_secretsmanager_secret_version.app : name => version.secret_string }
  sensitive   = true
}

output "dockerhub_secret_string" {
  description = "Content of the Docker Hub secret. Sensitive: exists so the environment root's tests can check it receives the right source; do not surface it in a root output."
  value       = aws_secretsmanager_secret_version.dockerhub.secret_string
  sensitive   = true
}

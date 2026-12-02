output "id" {
  description = "Cluster id (ARN) the services run in."
  value       = aws_ecs_cluster.main.id
}

output "name" {
  description = "Cluster name; the deploy workflow's health gate reads it."
  value       = aws_ecs_cluster.main.name
}

output "namespace_name" {
  description = "Name of the Cloud Map namespace; the API is reachable at api.<namespace>."
  value       = aws_service_discovery_private_dns_namespace.main.name
}

output "log_group_names" {
  description = "Log group name per service."
  value       = { for service, group in aws_cloudwatch_log_group.app : service => group.name }
}

output "log_group_arns" {
  description = "Log group ARN per service; the execution role may write only their streams."
  value       = { for service, group in aws_cloudwatch_log_group.app : service => group.arn }
}

output "api_registry_arn" {
  description = "ARN of the API's Cloud Map service, registered by the API's ECS service."
  value       = aws_service_discovery_service.api.arn
}

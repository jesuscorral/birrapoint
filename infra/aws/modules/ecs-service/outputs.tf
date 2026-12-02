output "name" {
  description = "Service name."
  value       = aws_ecs_service.this.name
}

output "service" {
  description = "The ECS service as planned (deployment settings, load balancer, service registries); read by the environment's wiring tests and the deploy health gate outputs."
  value       = aws_ecs_service.this
}

output "task_definition" {
  description = "The task definition as planned (size, roles, container definitions); read by the environment's wiring tests."
  value       = aws_ecs_task_definition.this
}

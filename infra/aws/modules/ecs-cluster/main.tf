# The ECS cluster, one log group per service and the Cloud Map private namespace through which the
# web nginx reaches the API (ADR-0023). Services (ecs-service module) run in the cluster.

resource "aws_ecs_cluster" "main" {
  name = var.name

  setting {
    name  = "containerInsights"
    value = "disabled"
  }
}

resource "aws_cloudwatch_log_group" "app" {
  for_each = toset(var.services)

  name              = "/birrapoint/${var.environment}/${each.key}"
  retention_in_days = 30
}

# Cloud Map: the web nginx resolves api.<namespace> per request through the VPC resolver
# (`resolver` directive). ECS Service Connect is not used: it publishes names in /etc/hosts, which
# the nginx resolver ignores.
resource "aws_service_discovery_private_dns_namespace" "main" {
  name = var.namespace_name
  vpc  = var.vpc_id
}

# The API's entry in the namespace: the only service reached by name (api.<namespace>). It lives
# here, not in the ecs-service module, so the generic service stays free of conditional resources.
resource "aws_service_discovery_service" "api" {
  name = "api"

  dns_config {
    namespace_id   = aws_service_discovery_private_dns_namespace.main.id
    routing_policy = "MULTIVALUE"

    dns_records {
      type = "A"
      ttl  = 10
    }
  }
}

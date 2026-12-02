# Plan-level tests of the ECS cluster module (FR-113): the cluster, one log group per service, the
# Cloud Map namespace and the API's service-discovery entry. The provider is mocked:
#   terraform -chdir=infra/aws/modules/ecs-cluster init -backend=false && terraform -chdir=infra/aws/modules/ecs-cluster test

mock_provider "aws" {}

variables {
  name           = "birrapoint-prod-ecs"
  environment    = "prod"
  vpc_id         = "vpc-0123456789abcdef0"
  namespace_name = "birrapoint-prod.local"
  services       = ["api", "web", "keycloak"]
}

run "cluster_and_namespace_are_named_from_their_inputs" {
  command = plan

  assert {
    condition     = aws_ecs_cluster.main.name == "birrapoint-prod-ecs"
    error_message = "cluster must be birrapoint-prod-ecs"
  }
  assert {
    condition     = aws_service_discovery_private_dns_namespace.main.name == "birrapoint-prod.local"
    error_message = "service discovery namespace must be birrapoint-prod.local"
  }
  assert {
    condition     = [for s in aws_ecs_cluster.main.setting : s.value if s.name == "containerInsights"] == ["disabled"]
    error_message = "Container Insights stays disabled (cost)"
  }
}

run "one_log_group_per_service_kept_thirty_days" {
  command = plan

  assert {
    condition     = toset(keys(aws_cloudwatch_log_group.app)) == toset(["api", "web", "keycloak"]) && aws_cloudwatch_log_group.app["api"].name == "/birrapoint/prod/api" && aws_cloudwatch_log_group.app["keycloak"].name == "/birrapoint/prod/keycloak"
    error_message = "log groups must be /birrapoint/<environment>/<service> for api, web and keycloak"
  }
  assert {
    condition     = alltrue([for g in aws_cloudwatch_log_group.app : g.retention_in_days == 30])
    error_message = "logs are kept 30 days"
  }
}

run "the_api_is_discoverable_by_name_for_the_web_tasks" {
  command = plan

  assert {
    condition     = aws_service_discovery_service.api.name == "api" && aws_service_discovery_service.api.dns_config[0].routing_policy == "MULTIVALUE" && one(aws_service_discovery_service.api.dns_config[0].dns_records).type == "A"
    error_message = "the web nginx resolves api.<namespace> with an A record"
  }
}

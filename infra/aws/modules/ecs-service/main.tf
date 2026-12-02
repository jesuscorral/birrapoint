# One ECS Fargate service (FR-046, ADR-0023), used for the API, Keycloak and the web frontend. The
# images carry no configuration or secrets (FR-043): configuration arrives as environment
# variables, and the services that read secrets get a Dapr init container and sidecar that read them
# from Secrets Manager with the service's IAM task role (secrets module).

locals {
  # ECS always pulls with the Docker Hub credentials in Secrets Manager (avoids anonymous rate limits).
  docker_hub_credentials = {
    repositoryCredentials = { credentialsParameter = var.repository_credentials_secret_arn }
  }

  log_config = {
    logDriver = "awslogs"
    options = {
      "awslogs-group"         = var.log_group_name
      "awslogs-region"        = var.region
      "awslogs-stream-prefix" = "ecs"
    }
  }

  # Init container + sidecar for the services that read secrets: the init container writes the Dapr
  # component into a task-level volume that daprd reads. The app container depends on daprd.
  dapr_containers = flatten([for dapr in var.dapr == null ? [] : [var.dapr] : [
    {
      name      = "dapr-init"
      image     = dapr.init_image
      essential = false
      command   = ["sh", "-c", "printf '%s' \"$DAPR_COMPONENT\" > /components/secretstore.yaml"]
      environment = [
        { name = "DAPR_COMPONENT", value = dapr.component_yaml },
      ]
      mountPoints      = [{ sourceVolume = "dapr-components", containerPath = "/components", readOnly = false }]
      logConfiguration = local.log_config
    },
    merge({
      name      = "daprd"
      image     = dapr.daprd_image
      essential = true
      # Only the app in the same task talks to the sidecar (awsvpc shares the network
      # namespace), so it listens on loopback only. No --app-port: the sidecar serves the app's
      # own calls and never calls it back.
      command = [
        "./daprd",
        "--app-id", dapr.app_id,
        "--resources-path", "/components",
        "--dapr-http-port", tostring(dapr.http_port),
        "--dapr-grpc-port", tostring(dapr.grpc_port),
        "--dapr-listen-addresses", "127.0.0.1",
        "--log-level", "warn",
        "--enable-metrics=false",
      ]
      dependsOn        = [{ containerName = "dapr-init", condition = "SUCCESS" }]
      mountPoints      = [{ sourceVolume = "dapr-components", containerPath = "/components", readOnly = true }]
      logConfiguration = local.log_config
    }, local.docker_hub_credentials),
  ]])

  app_container = merge(
    {
      name         = var.container_name
      image        = var.image
      essential    = true
      portMappings = [for port in var.container_ports : { containerPort = port, protocol = "tcp" }]
      environment  = [for name, value in var.environment : { name = name, value = value }]
    },
    var.dapr == null ? {} : { dependsOn = [{ containerName = "daprd", condition = "START" }] },
    { logConfiguration = local.log_config },
    local.docker_hub_credentials,
  )
}

resource "aws_ecs_task_definition" "this" {
  family                   = var.name
  requires_compatibilities = ["FARGATE"]
  network_mode             = "awsvpc"
  cpu                      = var.cpu
  memory                   = var.memory
  execution_role_arn       = var.execution_role_arn
  task_role_arn            = var.task_role_arn

  runtime_platform {
    operating_system_family = "LINUX"
    cpu_architecture        = "X86_64"
  }

  dynamic "volume" {
    for_each = var.dapr == null ? [] : [1]

    content {
      name = "dapr-components"
    }
  }

  container_definitions = jsonencode(concat(local.dapr_containers, [local.app_container]))
}

resource "aws_ecs_service" "this" {
  name            = var.name
  cluster         = var.cluster_id
  task_definition = aws_ecs_task_definition.this.arn
  launch_type     = "FARGATE"

  desired_count                      = var.desired_count
  deployment_minimum_healthy_percent = var.deployment_minimum_healthy_percent
  deployment_maximum_percent         = var.deployment_maximum_percent
  health_check_grace_period_seconds  = var.health_check_grace_period_seconds

  # Orders this service after the resources named in wait_for (the secret versions and IAM
  # policies its first task needs, the listener rule of its target group) without a module-level
  # depends_on, which would create a cycle between modules that reference each other.
  # This precondition exists only to create that ordering edge (ADR-0046): it reads var.wait_for so
  # the dependency reaches the resource. Do not remove it; .github/scripts/check-secret-ordering.sh
  # fails when the edge is lost.
  lifecycle {
    precondition {
      condition     = var.wait_for != null
      error_message = "wait_for must be a list (empty when the service waits for nothing)."
    }
  }

  deployment_circuit_breaker {
    enable   = true
    rollback = true
  }

  network_configuration {
    subnets          = var.subnet_ids
    security_groups  = var.security_group_ids
    assign_public_ip = true # egress only: there is no NAT gateway
  }

  dynamic "service_registries" {
    for_each = var.service_discovery == null ? [] : [var.service_discovery]

    content {
      registry_arn = service_registries.value.registry_arn
    }
  }

  dynamic "load_balancer" {
    for_each = var.load_balancer == null ? [] : [var.load_balancer]

    content {
      target_group_arn = load_balancer.value.target_group_arn
      container_name   = var.container_name
      container_port   = load_balancer.value.container_port
    }
  }

  propagate_tags = "SERVICE"
}

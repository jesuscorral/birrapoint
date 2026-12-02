# Plan/apply-level tests of the generic ecs-service module (FR-113), used for the API, Keycloak and
# the web frontend: image reference, Docker Hub credentials, container definition per input, the
# optional Dapr init container and sidecar, and the optional service discovery and load balancer.
# The provider is mocked, so no credentials are needed:
#   terraform -chdir=infra/aws/modules/ecs-service init -backend=false && terraform -chdir=infra/aws/modules/ecs-service test
# Tests that read the container definitions use `command = apply` (against the mocks): the JSON is
# only known after apply when it embeds other resources' attributes.

mock_provider "aws" {}

variables {
  name                              = "birrapoint-prod-api"
  cluster_id                        = "arn:aws:ecs:eu-central-1:111111111111:cluster/birrapoint-prod-ecs"
  cpu                               = 512
  memory                            = 1024
  execution_role_arn                = "arn:aws:iam::111111111111:role/birrapoint-prod-ecs-exec"
  task_role_arn                     = "arn:aws:iam::111111111111:role/birrapoint-prod-api-task"
  container_name                    = "api"
  image                             = "docker.io/acme/birrapoint-api:latest"
  container_ports                   = [8080]
  region                            = "eu-central-1"
  log_group_name                    = "/birrapoint/prod/api"
  repository_credentials_secret_arn = "arn:aws:secretsmanager:eu-central-1:111111111111:secret:birrapoint-prod-dockerhub-AbCdEf"
  subnet_ids                        = ["subnet-0a", "subnet-0b"]
  security_group_ids                = ["sg-0123456789abcdef0"]
  desired_count                     = 1
  environment = {
    ASPNETCORE_ENVIRONMENT          = "Production"
    Dispatch__SafetyNetPollInterval = "01:00:00"
  }
  dapr = {
    app_id         = "birrapoint-prod-api"
    component_yaml = "apiVersion: dapr.io/v1alpha1\nkind: Component\n"
    daprd_image    = "docker.io/daprio/daprd:1.16.0"
    init_image     = "public.ecr.aws/docker/library/busybox:1.37"
    http_port      = 3500
    grpc_port      = 50001
  }
  service_discovery = {
    registry_arn = "arn:aws:servicediscovery:eu-central-1:111111111111:service/srv-0123456789abcdef"
  }
}

run "image_is_rendered_from_the_input" {
  command = apply

  variables {
    image = "docker.io/acme/birrapoint-api-release:1.2.3"
  }

  assert {
    condition     = [for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : c.image if c.name == "api"] == ["docker.io/acme/birrapoint-api-release:1.2.3"]
    error_message = "the app container must run exactly the image it is given"
  }
  assert {
    condition     = aws_ecs_task_definition.this.family == "birrapoint-prod-api" && aws_ecs_service.this.name == "birrapoint-prod-api"
    error_message = "the task family and the service must be named from the name input"
  }
}

run "environment_and_ports_are_rendered_from_the_inputs" {
  command = apply

  assert {
    condition     = [for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : c.environment if c.name == "api"][0] == [{ name = "ASPNETCORE_ENVIRONMENT", value = "Production" }, { name = "Dispatch__SafetyNetPollInterval", value = "01:00:00" }]
    error_message = "the environment must be rendered as name/value pairs sorted by name"
  }
  assert {
    condition     = [for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : c.portMappings if c.name == "api"][0] == [{ containerPort = 8080, protocol = "tcp" }]
    error_message = "one tcp port mapping per container port"
  }
  assert {
    condition     = aws_ecs_task_definition.this.cpu == "512" && aws_ecs_task_definition.this.memory == "1024" && aws_ecs_task_definition.this.requires_compatibilities == toset(["FARGATE"]) && aws_ecs_task_definition.this.network_mode == "awsvpc"
    error_message = "the task is a Fargate awsvpc task of the given size"
  }
}

run "docker_hub_credentials_on_every_docker_hub_container" {
  command = apply

  assert {
    condition = alltrue([for c in jsondecode(aws_ecs_task_definition.this.container_definitions) :
      c.repositoryCredentials.credentialsParameter == "arn:aws:secretsmanager:eu-central-1:111111111111:secret:birrapoint-prod-dockerhub-AbCdEf" if startswith(c.image, "docker.io/")
    ])
    error_message = "every Docker Hub container (daprd included) must pull with repositoryCredentials"
  }
  assert {
    condition     = alltrue([for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : !contains(keys(c), "repositoryCredentials") if c.name == "dapr-init"])
    error_message = "dapr-init pulls from public ECR and must not carry repositoryCredentials"
  }
}

run "daprd_is_hardened" {
  command = apply

  assert {
    condition     = [for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : c.command[index(c.command, "--dapr-listen-addresses") + 1] == "127.0.0.1" if c.name == "daprd"][0]
    error_message = "daprd must listen on 127.0.0.1 only"
  }
  assert {
    condition     = [for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : contains(c.command, "--enable-metrics=false") if c.name == "daprd"][0]
    error_message = "daprd metrics must be disabled"
  }
  assert {
    condition     = contains([for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : c.name], "dapr-init")
    error_message = "the task needs the init container that writes the Dapr component"
  }
  assert {
    condition     = [for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : c.command[index(c.command, "--app-id") + 1] if c.name == "daprd"] == ["birrapoint-prod-api"]
    error_message = "daprd must use the Dapr app id it is given"
  }
}

run "dapr_init_and_sidecar_come_before_the_app" {
  command = apply

  assert {
    condition     = [for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : c.name] == ["dapr-init", "daprd", "api"]
    error_message = "with Dapr the task runs dapr-init, daprd and then the app"
  }
  assert {
    condition     = [for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : c.dependsOn if c.name == "api"] == [[{ containerName = "daprd", condition = "START" }]]
    error_message = "the app container must wait for the daprd sidecar"
  }
  assert {
    condition     = [for v in aws_ecs_task_definition.this.volume : v.name] == ["dapr-components"]
    error_message = "the Dapr component volume is shared by the init container and the sidecar"
  }
}

run "no_dapr_means_a_single_container_without_volume" {
  command = apply

  variables {
    name           = "birrapoint-prod-web"
    container_name = "web"
    image          = "docker.io/acme/birrapoint-web:latest"
    task_role_arn  = null
    dapr           = null
  }

  assert {
    condition     = [for c in jsondecode(aws_ecs_task_definition.this.container_definitions) : c.name] == ["web"]
    error_message = "without Dapr the task runs only the app container"
  }
  assert {
    condition     = !contains(keys(jsondecode(aws_ecs_task_definition.this.container_definitions)[0]), "dependsOn") && length(aws_ecs_task_definition.this.volume) == 0
    error_message = "without Dapr there is no dependsOn and no volume"
  }
  assert {
    condition     = aws_ecs_task_definition.this.task_role_arn == null
    error_message = "a task without secrets gets no task role"
  }
}

run "service_discovery_and_load_balancer_are_optional" {
  command = plan

  variables {
    service_discovery = null
    load_balancer     = null
  }

  assert {
    condition     = length(aws_ecs_service.this.service_registries) == 0 && length(aws_ecs_service.this.load_balancer) == 0
    error_message = "without them the service has neither a service registry nor a load balancer attachment"
  }
}

run "service_discovery_and_load_balancer_are_rendered_when_given" {
  command = plan

  variables {
    load_balancer = {
      target_group_arn = "arn:aws:elasticloadbalancing:eu-central-1:111111111111:targetgroup/birrapoint-prod-api-tg/0123456789abcdef"
      container_port   = 8080
    }
  }

  assert {
    condition     = one(aws_ecs_service.this.service_registries).registry_arn == "arn:aws:servicediscovery:eu-central-1:111111111111:service/srv-0123456789abcdef"
    error_message = "the service registers in Cloud Map with the given registry"
  }
  assert {
    condition     = one(aws_ecs_service.this.load_balancer).container_name == "api" && one(aws_ecs_service.this.load_balancer).container_port == 8080 && one(aws_ecs_service.this.load_balancer).target_group_arn == "arn:aws:elasticloadbalancing:eu-central-1:111111111111:targetgroup/birrapoint-prod-api-tg/0123456789abcdef"
    error_message = "the load balancer attachment must name the app container and its port"
  }
}

run "deployment_settings_are_optional" {
  command = plan

  variables {
    desired_count                      = 1
    deployment_minimum_healthy_percent = 0
    deployment_maximum_percent         = 100
    health_check_grace_period_seconds  = 600
  }

  assert {
    condition     = aws_ecs_service.this.desired_count == 1 && aws_ecs_service.this.deployment_minimum_healthy_percent == 0 && aws_ecs_service.this.deployment_maximum_percent == 100 && aws_ecs_service.this.health_check_grace_period_seconds == 600
    error_message = "a single-instance service stops the old task before starting the new one and waits for its first start"
  }
  assert {
    condition     = one(aws_ecs_service.this.deployment_circuit_breaker).enable == true && one(aws_ecs_service.this.deployment_circuit_breaker).rollback == true
    error_message = "a failed deployment must roll back"
  }
}

run "deployment_settings_are_not_sent_when_not_given" {
  command = plan

  variables {
    desired_count = 2
  }

  assert {
    condition     = aws_ecs_service.this.desired_count == 2 && aws_ecs_service.this.deployment_minimum_healthy_percent == null && aws_ecs_service.this.deployment_maximum_percent == null && aws_ecs_service.this.health_check_grace_period_seconds == null
    error_message = "unset percentages and grace period are not sent, so the ECS defaults (100 / 200, no grace period) apply"
  }
}

run "tasks_get_a_public_ip_for_egress_only" {
  command = plan

  assert {
    condition     = one(aws_ecs_service.this.network_configuration).assign_public_ip == true && aws_ecs_service.this.launch_type == "FARGATE" && aws_ecs_service.this.propagate_tags == "SERVICE"
    error_message = "tasks have a public IP only for egress (there is no NAT gateway); the service runs on Fargate and propagates its tags"
  }
}

run "wait_for_must_be_a_list" {
  command = plan

  variables {
    wait_for = null
  }

  expect_failures = [aws_ecs_service.this]
}

run "wait_for_changes_no_attribute_of_the_service" {
  command = plan

  variables {
    wait_for = ["secret-version-id-1", "policy-id-1", "listener-rule-arn-1"]
  }

  assert {
    condition     = aws_ecs_service.this.name == "birrapoint-prod-api"
    error_message = "a wait_for list must not change any attribute of the service"
  }
}

run "outputs_expose_what_other_modules_need" {
  command = apply

  assert {
    condition     = output.name == "birrapoint-prod-api" && output.task_definition.arn == aws_ecs_task_definition.this.arn && output.service.task_definition == aws_ecs_task_definition.this.arn
    error_message = "the module must expose the service name, its task definition and the service itself (the deploy health gate compares their task definition ARNs)"
  }
}

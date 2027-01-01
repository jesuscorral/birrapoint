# Plan/apply-level tests of the prod environment root (ADR-0023, FR-117): variable validations, image
# selection end to end, wiring between modules (names, URLs, environment values, secrets) and the
# rules the root decides (task sizes, single-instance services, Dapr, Neon settings). Every provider
# is mocked, so no credentials are needed and nothing is created:
#   terraform -chdir=infra/aws/environments/prod init -backend=false && terraform -chdir=infra/aws/environments/prod test
# Tests that read the task definitions (they embed the CloudFront domains) or compare one resource's
# attribute with another's id use `command = apply` (against the mocks): ids are unknown during a
# plain plan.

mock_provider "aws" {
  mock_data "aws_availability_zones" {
    defaults = {
      names = ["eu-central-1a", "eu-central-1b", "eu-central-1c"]
    }
  }

  # Provider-side validation rejects the random strings mocks generate for ARN attributes that
  # other resources consume. (Secret ARNs are only embedded in JSON policies, so they stay
  # distinct per secret.)
  mock_resource "aws_lb" {
    defaults = {
      arn = "arn:aws:elasticloadbalancing:eu-central-1:111111111111:loadbalancer/app/birrapoint-prod-alb/0123456789abcdef"
    }
  }
  mock_resource "aws_lb_listener" {
    defaults = {
      arn = "arn:aws:elasticloadbalancing:eu-central-1:111111111111:listener/app/birrapoint-prod-alb/0123456789abcdef/0123456789abcdef"
    }
  }
  mock_resource "aws_lb_target_group" {
    defaults = {
      arn = "arn:aws:elasticloadbalancing:eu-central-1:111111111111:targetgroup/birrapoint-prod-tg/0123456789abcdef"
    }
  }
  mock_resource "aws_iam_role" {
    defaults = {
      arn = "arn:aws:iam::111111111111:role/birrapoint-prod-role"
    }
  }
  mock_resource "aws_service_discovery_service" {
    defaults = {
      arn = "arn:aws:servicediscovery:eu-central-1:111111111111:service/srv-0123456789abcdef"
    }
  }
}
mock_provider "neon" {}
mock_provider "cloudamqp" {}
mock_provider "random" {}

variables {
  image_namespace    = "acme"
  smtp_host          = "smtp.example.com"
  smtp_from_address  = "no-reply@example.com"
  smtp_password      = "not-a-real-password"
  dockerhub_username = "hubuser"
  dockerhub_token    = "dckr_pat_fake"
  environment        = "PROD"
  release_version    = "latest"
}

# --- Images and version variables (same logic as the Azure root) -------------------------------

run "latest_images_when_requested" {
  command = apply

  assert {
    condition     = local.images.api == "docker.io/acme/birrapoint-api:latest" && local.images.web == "docker.io/acme/birrapoint-web:latest" && local.images.keycloak == "docker.io/acme/birrapoint-keycloak:latest"
    error_message = "images must default to docker.io/<ns>/birrapoint-<c>:latest"
  }
  assert {
    condition     = [for c in jsondecode(module.api.task_definition.container_definitions) : c.image if c.name == "api"][0] == "docker.io/acme/birrapoint-api:latest"
    error_message = "the api task must run the api image"
  }
}

run "released_version_uses_release_repositories" {
  command = apply

  variables {
    release_version = "1.2.3"
  }

  assert {
    condition     = local.images.api == "docker.io/acme/birrapoint-api-release:1.2.3" && local.images.web == "docker.io/acme/birrapoint-web-release:1.2.3" && local.images.keycloak == "docker.io/acme/birrapoint-keycloak-release:1.2.3"
    error_message = "X.Y.Z must use the -release repositories"
  }
  assert {
    condition     = [for c in jsondecode(module.web.task_definition.container_definitions) : c.image if c.name == "web"][0] == "docker.io/acme/birrapoint-web-release:1.2.3"
    error_message = "the web task must run the release image"
  }
}

run "per_component_override" {
  command = plan

  variables {
    release_version  = "1.2.3"
    api_version      = "1.3.0"
    keycloak_version = "latest"
  }

  assert {
    condition     = local.images.api == "docker.io/acme/birrapoint-api-release:1.3.0" && local.images.web == "docker.io/acme/birrapoint-web-release:1.2.3" && local.images.keycloak == "docker.io/acme/birrapoint-keycloak:latest"
    error_message = "component versions must override release_version for that component only"
  }
}

run "invalid_release_version_is_rejected" {
  command = plan

  variables {
    release_version = "v1.2"
  }

  expect_failures = [var.release_version]
}

run "invalid_component_version_is_rejected" {
  command = plan

  variables {
    web_version = "1.2"
  }

  expect_failures = [var.web_version]
}

run "release_version_is_required" {
  command = plan

  variables {
    release_version = null
  }

  expect_failures = [var.release_version]
}

run "placeholder_image_namespace_is_rejected" {
  command = plan

  variables {
    image_namespace = "CHANGE-ME"
  }

  expect_failures = [var.image_namespace]
}

run "invalid_environment_is_rejected" {
  command = plan

  variables {
    environment = "p"
  }

  expect_failures = [var.environment]
}

# --- Naming (ADR-0021) -------------------------------------------------------------------------

run "resource_names_follow_the_convention" {
  command = plan

  assert {
    condition     = module.ecs_cluster.name == "birrapoint-prod-ecs"
    error_message = "cluster must be birrapoint-prod-ecs"
  }
  assert {
    condition     = module.api.name == "birrapoint-prod-api" && module.web.name == "birrapoint-prod-web" && module.keycloak.name == "birrapoint-prod-kc"
    error_message = "services must be birrapoint-prod-api/-web/-kc"
  }
  assert {
    condition     = module.alb.name == "birrapoint-prod-alb" && module.network.vpc_name == "birrapoint-prod-vpc"
    error_message = "ALB and VPC must be birrapoint-prod-alb/-vpc"
  }
  assert {
    condition     = module.cloudfront.comments.web == "birrapoint-prod-web" && module.cloudfront.comments.keycloak == "birrapoint-prod-kc"
    error_message = "distributions must be commented birrapoint-prod-web/-kc"
  }
  assert {
    condition     = module.neon.project_name == "birrapoint-prod-aws-neon"
    error_message = "neon project must be birrapoint-prod-aws-neon (the Azure root owns birrapoint-prod-neon in the shared Neon account; teardown.ps1 verifies the name)"
  }
  assert {
    condition     = module.ecs_cluster.namespace_name == "birrapoint-prod.local"
    error_message = "service discovery namespace must be birrapoint-prod.local"
  }
}

run "environment_is_lower_cased_in_every_name" {
  command = plan

  variables {
    environment = "Dev"
  }

  assert {
    condition     = module.ecs_cluster.name == "birrapoint-dev-ecs" && module.api.name == "birrapoint-dev-api" && module.alb.name == "birrapoint-dev-alb" && module.network.vpc_name == "birrapoint-dev-vpc" && module.neon.project_name == "birrapoint-dev-aws-neon" && module.ecs_cluster.namespace_name == "birrapoint-dev.local"
    error_message = "every resource must be named birrapoint-<lower-cased environment>-<acronym> (ADR-0021)"
  }
}

# --- ECS services --------------------------------------------------------------------------------

run "api_is_internal_and_single_instance" {
  command = plan

  assert {
    condition     = length(module.api.service.load_balancer) == 0
    error_message = "the API must have no load balancer attachment"
  }
  assert {
    condition     = module.api.service.desired_count == 1 && module.api.service.deployment_minimum_healthy_percent == 0 && module.api.service.deployment_maximum_percent == 100
    error_message = "the API runs exactly one task and never two at once"
  }
  assert {
    condition     = length(module.api.service.service_registries) == 1
    error_message = "the API registers in Cloud Map for the web nginx"
  }
  assert {
    condition     = length(module.web.service.load_balancer) == 1 && length(module.keycloak.service.load_balancer) == 1
    error_message = "web and Keycloak attach to their target groups"
  }
}

run "keycloak_never_overlaps_during_deployment" {
  command = plan

  assert {
    condition     = module.keycloak.service.desired_count == 1 && module.keycloak.service.deployment_minimum_healthy_percent == 0 && module.keycloak.service.deployment_maximum_percent == 100
    error_message = "Keycloak runs one task (KC_CACHE=local, no clustering) and a deployment stops the old task before starting the new one"
  }
  assert {
    condition     = module.keycloak.service.health_check_grace_period_seconds == 600
    error_message = "Keycloak's first start imports the realm: the ALB health check must wait 600 s"
  }
}

run "web_replicas_follow_the_variable" {
  command = plan

  variables {
    web_min_replicas = 2
  }

  assert {
    condition     = module.web.service.desired_count == 2
    error_message = "web desired_count must be web_min_replicas"
  }
}

run "task_sizes_are_decided_by_the_root" {
  command = plan

  assert {
    condition     = module.api.task_definition.cpu == "512" && module.api.task_definition.memory == "1024" && module.keycloak.task_definition.cpu == "1024" && module.keycloak.task_definition.memory == "2048" && module.web.task_definition.cpu == "256" && module.web.task_definition.memory == "512"
    error_message = "task sizes must stay api 512/1024, keycloak 1024/2048, web 256/512"
  }
}

run "dapr_sidecar_only_where_secrets_are_read" {
  command = apply

  assert {
    condition     = contains([for c in jsondecode(module.api.task_definition.container_definitions) : c.name], "daprd") && contains([for c in jsondecode(module.keycloak.task_definition.container_definitions) : c.name], "daprd")
    error_message = "API and Keycloak tasks need the daprd sidecar"
  }
  assert {
    condition     = !contains([for c in jsondecode(module.web.task_definition.container_definitions) : c.name], "daprd")
    error_message = "the web task reads no secrets and must not have a sidecar"
  }
  assert {
    condition     = contains([for c in jsondecode(module.api.task_definition.container_definitions) : c.name], "dapr-init")
    error_message = "the API task needs the init container that writes the Dapr component"
  }
}

run "dapr_secret_store_name_reaches_the_apps_and_the_component" {
  command = apply

  variables {
    dapr_secret_store_name = "vaultstore"
  }

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Dapr__SecretStore"] == ["vaultstore"]
    error_message = "the API must name the Dapr secret store component"
  }
  assert {
    condition     = [for e in [for c in jsondecode(module.keycloak.task_definition.container_definitions) : c if c.name == "keycloak"][0].environment : e.value if e.name == "DAPR_SECRET_STORE"] == ["vaultstore"]
    error_message = "Keycloak must name the Dapr secret store component"
  }
  assert {
    condition     = strcontains([for c in jsondecode(module.api.task_definition.container_definitions) : [for e in c.environment : e.value if e.name == "DAPR_COMPONENT"][0] if c.name == "dapr-init"][0], "name: vaultstore")
    error_message = "the component written by dapr-init must carry the configured name"
  }
}

run "keycloak_proxy_settings" {
  command = apply

  assert {
    condition     = [for e in [for c in jsondecode(module.keycloak.task_definition.container_definitions) : c if c.name == "keycloak"][0].environment : e.value if e.name == "KC_PROXY_HEADERS"] == ["forwarded"]
    error_message = "Keycloak must trust the Forwarded header (the ALB overwrites X-Forwarded-Proto)"
  }
  assert {
    condition     = [for e in [for c in jsondecode(module.keycloak.task_definition.container_definitions) : c if c.name == "keycloak"][0].environment : e.value if e.name == "KC_HOSTNAME"] == [local.keycloak_url]
    error_message = "KC_HOSTNAME must be the public Keycloak URL"
  }
  assert {
    condition     = local.keycloak_url == "https://${module.cloudfront.domain_names["keycloak"]}" && local.web_url == "https://${module.cloudfront.domain_names["web"]}"
    error_message = "public URLs are the CloudFront domains over https"
  }
}

run "apps_receive_each_others_urls" {
  command = apply

  # The CloudFront domains are only known after apply: fixed ones let the plan show every URL.
  override_module {
    target = module.cloudfront
    outputs = {
      domain_names = {
        web      = "web.cloudfront.test"
        keycloak = "keycloak.cloudfront.test"
      }
      comments = {
        web      = "birrapoint-prod-web"
        keycloak = "birrapoint-prod-kc"
      }
      origin_verify_values = {
        web      = ["origin-web"]
        keycloak = ["origin-keycloak"]
      }
    }
  }

  assert {
    condition     = [for e in [for c in jsondecode(module.web.task_definition.container_definitions) : c if c.name == "web"][0].environment : e.value if e.name == "API_UPSTREAM"] == ["http://api.birrapoint-prod.local:8080"]
    error_message = "the web app must proxy to the API's Cloud Map name"
  }
  assert {
    condition     = [for e in [for c in jsondecode(module.web.task_definition.container_definitions) : c if c.name == "web"][0].environment : e.value if e.name == "KEYCLOAK_URL"] == ["https://keycloak.cloudfront.test"]
    error_message = "the web app must be told Keycloak's public URL"
  }
  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Keycloak__Authority"] == ["https://keycloak.cloudfront.test/realms/birrapoint"]
    error_message = "the API must validate tokens against the birrapoint realm of Keycloak"
  }
  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Frontend__BaseUrl"] == ["https://web.cloudfront.test"]
    error_message = "the API must be told the PWA's public URL"
  }
  assert {
    condition     = [for e in [for c in jsondecode(module.keycloak.task_definition.container_definitions) : c if c.name == "keycloak"][0].environment : e.value if e.name == "SPA_URL"] == ["https://web.cloudfront.test"]
    error_message = "Keycloak must be told the PWA's public URL"
  }
}

# --- Secrets and IAM wiring ----------------------------------------------------------------------

run "keycloak_reads_the_secrets_the_secrets_module_holds" {
  command = apply

  assert {
    condition     = [for e in [for c in jsondecode(module.keycloak.task_definition.container_definitions) : c if c.name == "keycloak"][0].environment : e.value if e.name == "DAPR_SECRETS"][0] == "API_ADMIN_CLIENT_SECRET=Keycloak--AdminClientSecret,KC_BOOTSTRAP_ADMIN_PASSWORD=keycloak-bootstrap-admin-password,KC_DB_PASSWORD=keycloak-db-password,SMTP_PASSWORD=Smtp--Password"
    error_message = "Keycloak's DAPR_SECRETS must map each variable to its secret name"
  }
  assert {
    condition     = contains(module.secrets.secret_names, "Smtp--Password")
    error_message = "the SMTP password secret must exist when smtp_password is set"
  }
}

run "no_smtp_password_means_no_smtp_secret_end_to_end" {
  command = apply

  variables {
    smtp_password = ""
  }

  assert {
    condition     = [for e in [for c in jsondecode(module.keycloak.task_definition.container_definitions) : c if c.name == "keycloak"][0].environment : e.value if e.name == "DAPR_SECRETS"][0] == "API_ADMIN_CLIENT_SECRET=Keycloak--AdminClientSecret,KC_BOOTSTRAP_ADMIN_PASSWORD=keycloak-bootstrap-admin-password,KC_DB_PASSWORD=keycloak-db-password"
    error_message = "DAPR_SECRETS must omit SMTP_PASSWORD when there is no password"
  }
  assert {
    condition     = !contains(module.secrets.secret_names, "Smtp--Password")
    error_message = "without smtp_password the SMTP secret must not exist"
  }
}

run "task_roles_reach_the_right_services" {
  command = apply

  assert {
    condition     = module.web.task_definition.task_role_arn == null
    error_message = "the web task has no role and so no secret access"
  }
  assert {
    condition     = module.api.task_definition.task_role_arn == module.secrets.task_role_arns["api"] && module.keycloak.task_definition.task_role_arn == module.secrets.task_role_arns["keycloak"]
    error_message = "the API and Keycloak tasks must run with their own task roles"
  }
  assert {
    condition     = module.api.task_definition.execution_role_arn == module.secrets.execution_role_arn && module.web.task_definition.execution_role_arn == module.secrets.execution_role_arn && module.keycloak.task_definition.execution_role_arn == module.secrets.execution_role_arn
    error_message = "every task must use the execution role that reads the Docker Hub credentials"
  }
}

run "empty_dockerhub_username_is_rejected" {
  command = plan

  variables {
    dockerhub_username = ""
  }

  expect_failures = [var.dockerhub_username]
}

run "blank_dockerhub_username_is_rejected" {
  command = plan

  variables {
    dockerhub_username = "   "
  }

  expect_failures = [var.dockerhub_username]
}

run "empty_dockerhub_token_is_rejected" {
  command = plan

  variables {
    dockerhub_token = ""
  }

  expect_failures = [var.dockerhub_token]
}

run "blank_dockerhub_token_is_rejected" {
  command = plan

  variables {
    dockerhub_token = "  "
  }

  expect_failures = [var.dockerhub_token]
}

run "dockerhub_credentials_always_wired" {
  command = apply

  assert {
    condition     = module.secrets.dockerhub_secret_arn != null
    error_message = "the Docker Hub credentials secret is always created"
  }
  assert {
    condition = alltrue([for td in [module.api.task_definition, module.web.task_definition, module.keycloak.task_definition] :
      alltrue([for c in jsondecode(td.container_definitions) : contains(keys(c), "repositoryCredentials") if startswith(c.image, "docker.io/")])
    ])
    error_message = "every Docker Hub container (daprd included) must pull with repositoryCredentials"
  }
  assert {
    condition = alltrue([for td in [module.api.task_definition, module.keycloak.task_definition] :
      alltrue([for c in jsondecode(td.container_definitions) : !contains(keys(c), "repositoryCredentials") if c.name == "dapr-init"])
    ])
    error_message = "dapr-init pulls from public ECR and must not carry repositoryCredentials"
  }
  assert {
    condition     = [for c in jsondecode(module.web.task_definition.container_definitions) : c.repositoryCredentials.credentialsParameter][0] == module.secrets.dockerhub_secret_arn
    error_message = "the containers must pull with the credentials the secrets module stores"
  }
}

# --- Origin secret wiring (ALB rule <-> CloudFront header) -----------------------------------------

run "origin_secrets_match_between_alb_and_cloudfront" {
  command = apply

  assert {
    condition     = module.alb.origin_verify_values.web == toset([random_password.origin_verify_web.result])
    error_message = "the web rule must require the web origin secret"
  }
  assert {
    condition     = module.alb.origin_verify_values.keycloak == toset([random_password.origin_verify_keycloak.result])
    error_message = "the Keycloak rule must require the Keycloak origin secret"
  }
  assert {
    condition     = module.cloudfront.origin_verify_values.web == [random_password.origin_verify_web.result]
    error_message = "the web distribution must send the web origin secret"
  }
  assert {
    condition     = module.cloudfront.origin_verify_values.keycloak == [random_password.origin_verify_keycloak.result]
    error_message = "the Keycloak distribution must send the Keycloak origin secret"
  }
  assert {
    condition     = random_password.origin_verify_web.result != random_password.origin_verify_keycloak.result
    error_message = "web and Keycloak must use different origin secrets"
  }
}

# --- No secret in plain environment ---------------------------------------------------------------

run "no_secret_value_in_container_environment" {
  command = apply

  assert {
    condition     = length(setintersection(toset(flatten([for td in [module.api.task_definition, module.keycloak.task_definition, module.web.task_definition] : [for c in jsondecode(td.container_definitions) : [for e in try(c.environment, []) : e.value]]])), toset(nonsensitive(values(module.secrets.secret_values))))) == 0
    error_message = "no secret value may appear in a container environment"
  }
  assert {
    condition     = length(setintersection(toset(flatten([for td in [module.api.task_definition, module.keycloak.task_definition, module.web.task_definition] : [for c in jsondecode(td.container_definitions) : [for e in try(c.environment, []) : e.value]]])), toset([nonsensitive(random_password.origin_verify_web.result), nonsensitive(random_password.origin_verify_keycloak.result), nonsensitive(random_password.api_admin_client_secret.result), nonsensitive(random_password.keycloak_admin.result), nonsensitive(module.neon.keycloak_role_password)]))) == 0
    error_message = "origin secrets and passwords must not reach any container environment"
  }
}

# --- Neon (same as Azure) ------------------------------------------------------------------------

run "neon_org_id_reaches_the_project" {
  command = plan

  variables {
    neon_org_id = "org-test-1"
  }

  assert {
    condition     = module.neon.org_id == "org-test-1"
    error_message = "neon_org_id must be passed to the Neon project"
  }
}

# --- Tags: the teardown sweep finds a deployment's resources by tag -------------------------

run "provider_default_tags_include_the_lower_cased_environment" {
  command = plan

  variables {
    environment = "STAGING"
  }

  assert {
    condition     = local.default_tags["environment"] == "staging"
    error_message = "every resource must carry environment=<lower-cased environment> (teardown.ps1 selects by it)"
  }
  assert {
    condition     = local.default_tags["application"] == "birrapoint"
    error_message = "every resource must keep the application=birrapoint tag from var.tags"
  }
}

run "environment_tag_wins_over_a_custom_tags_variable" {
  command = plan

  variables {
    tags = {
      application = "birrapoint"
      environment = "somethingelse"
      team        = "beer"
    }
  }

  assert {
    condition     = local.default_tags["environment"] == "prod" && local.default_tags["team"] == "beer"
    error_message = "the environment tag derives from var.environment and cannot be overridden through var.tags; other tags are kept"
  }
}

# --- Outputs read by the deploy workflow's health gate (ecs-health.sh) --------------------------

run "task_definition_arns_output_matches_the_services" {
  command = apply

  assert {
    condition     = output.ecs_task_definition_arns.api == module.api.task_definition.arn && output.ecs_task_definition_arns.web == module.web.task_definition.arn && output.ecs_task_definition_arns.keycloak == module.keycloak.task_definition.arn
    error_message = "ecs_task_definition_arns must map api/web/keycloak to the task definitions the services run"
  }
  assert {
    condition     = output.ecs_task_definition_arns.api == module.api.service.task_definition && output.ecs_task_definition_arns.web == module.web.service.task_definition && output.ecs_task_definition_arns.keycloak == module.keycloak.service.task_definition
    error_message = "each ARN must equal its service's task_definition, which the health gate compares with the PRIMARY deployment"
  }
  assert {
    condition     = toset(keys(output.ecs_task_definition_arns)) == toset(keys(output.ecs_service_names))
    error_message = "ecs_task_definition_arns and ecs_service_names must have the same keys"
  }
  assert {
    condition     = output.ecs_cluster_name == module.ecs_cluster.name && output.environment == "prod" && output.region == "eu-central-1"
    error_message = "the deploy workflow reads the cluster, the environment and the region from the outputs"
  }
}

run "messaging_poll_interval_defaults_to_ten_minutes" {
  command = apply

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Messaging__Transport__PollingInterval"] == ["00:10:00"]
    error_message = "the API must receive Messaging__Transport__PollingInterval=00:10:00 by default"
  }
}

run "messaging_poll_interval_is_configurable" {
  command = apply

  variables {
    messaging_poll_interval = "00:02:00"
  }

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Messaging__Transport__PollingInterval"] == ["00:02:00"]
    error_message = "messaging_poll_interval must reach the API container"
  }
}

run "invalid_messaging_poll_interval_is_rejected" {
  command = plan

  variables {
    messaging_poll_interval = "10m"
  }

  expect_failures = [var.messaging_poll_interval]
}

run "zero_messaging_poll_interval_is_rejected" {
  command = plan

  variables {
    messaging_poll_interval = "00:00:00"
  }

  expect_failures = [var.messaging_poll_interval]
}

run "messaging_outbox_query_delay_defaults_to_ten_minutes" {
  command = apply

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Messaging__Outbox__QueryDelay"] == ["00:10:00"]
    error_message = "the API must receive Messaging__Outbox__QueryDelay=00:10:00 by default"
  }
}

run "messaging_outbox_query_delay_is_configurable" {
  command = apply

  variables {
    messaging_outbox_query_delay = "00:02:00"
  }

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Messaging__Outbox__QueryDelay"] == ["00:02:00"]
    error_message = "messaging_outbox_query_delay must reach the API container"
  }
}

run "invalid_messaging_outbox_query_delay_is_rejected" {
  command = plan

  variables {
    messaging_outbox_query_delay = "10m"
  }

  expect_failures = [var.messaging_outbox_query_delay]
}

run "zero_messaging_outbox_query_delay_is_rejected" {
  command = plan

  variables {
    messaging_outbox_query_delay = "00:00:00"
  }

  expect_failures = [var.messaging_outbox_query_delay]
}

run "messaging_maintenance_interval_defaults_to_ten_minutes" {
  command = apply

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Messaging__Transport__MaintenanceInterval"] == ["00:10:00"]
    error_message = "the API must receive Messaging__Transport__MaintenanceInterval=00:10:00 by default"
  }
}

run "messaging_maintenance_interval_is_configurable" {
  command = apply

  variables {
    messaging_maintenance_interval = "00:02:00"
  }

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Messaging__Transport__MaintenanceInterval"] == ["00:02:00"]
    error_message = "messaging_maintenance_interval must reach the API container"
  }
}

run "invalid_messaging_maintenance_interval_is_rejected" {
  command = plan

  variables {
    messaging_maintenance_interval = "10m"
  }

  expect_failures = [var.messaging_maintenance_interval]
}

run "zero_messaging_maintenance_interval_is_rejected" {
  command = plan

  variables {
    messaging_maintenance_interval = "00:00:00"
  }

  expect_failures = [var.messaging_maintenance_interval]
}

run "keycloak_housekeeping_interval_keeps_neon_asleep" {
  command = apply

  assert {
    condition     = [for e in [for c in jsondecode(module.keycloak.task_definition.container_definitions) : c if c.name == "keycloak"][0].environment : e.value if e.name == "KC_SPI_SCHEDULED_INTERVAL"] == ["21600"]
    error_message = "Keycloak housekeeping must run every 6 h, not the 15 min default (Neon compute budget, ADR-0025)"
  }
}

# --- API health (FR-048) -------------------------------------------------------------------
# The API has no ALB target group and its image has no curl, so ECS has no probe for it: nothing may
# probe /health (its Postgres check would keep Neon awake 24/7, ADR-0025). /alive is for manual use.

run "no_health_probe_hits_the_api_or_the_db_check" {
  command = apply

  assert {
    condition     = alltrue([for path in values(module.alb.health_check_paths) : !startswith(path, "/health") || path == "/health/live"])
    error_message = "target groups must not check /health or /health/ready (DB checks keep Neon awake)"
  }
  assert {
    condition     = length(module.api.service.load_balancer) == 0
    error_message = "the API is reached through Cloud Map only; it has no target group"
  }
  assert {
    condition     = alltrue([for c in jsondecode(module.api.task_definition.container_definitions) : !contains(keys(c), "healthCheck")])
    error_message = "the API container must define no healthCheck at all (no curl in the image; /health or /health/ready would keep Neon awake)"
  }
}

# FR-192: the anonymous rate limit partitions by visitor address, so the API must skip the three
# proxies (CloudFront, ALB, nginx) when it reads X-Forwarded-For.
run "api_skips_the_three_proxies_to_find_the_client_address" {
  command = apply

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "ForwardedHeaders__ClientIpHops"] == ["3"]
    error_message = "the API must receive ForwardedHeaders__ClientIpHops=3"
  }
  assert {
    condition     = length([for e in concat([for c in jsondecode(module.web.task_definition.container_definitions) : c if c.name == "web"][0].environment, [for c in jsondecode(module.keycloak.task_definition.container_definitions) : c if c.name == "keycloak"][0].environment) : e if e.name == "ForwardedHeaders__ClientIpHops"]) == 0
    error_message = "only the API reads ForwardedHeaders__ClientIpHops"
  }
}

# --- Payment secrets (US53, FR-212) -------------------------------------------------------------

run "stripe_secrets_are_stored_and_are_no_plain_setting" {
  command = apply

  variables {
    stripe_secret_key     = "not-a-real-key"
    stripe_webhook_secret = "not-a-real-webhook-secret"
  }

  assert {
    condition     = contains(module.secrets.secret_names, "Stripe--SecretKey") && contains(module.secrets.secret_names, "Stripe--WebhookSecret")
    error_message = "both payment secrets must be in the secret store"
  }
  assert {
    condition     = !strcontains(join("", [module.api.task_definition.container_definitions, module.web.task_definition.container_definitions, module.keycloak.task_definition.container_definitions]), "not-a-real-key") && !strcontains(join("", [module.api.task_definition.container_definitions, module.web.task_definition.container_definitions, module.keycloak.task_definition.container_definitions]), "not-a-real-webhook-secret")
    error_message = "no container may receive a payment secret as a setting"
  }
  assert {
    condition     = !strcontains(join("", [module.api.task_definition.container_definitions, module.web.task_definition.container_definitions, module.keycloak.task_definition.container_definitions]), "Stripe--")
    error_message = "Keycloak must not be told to load a payment secret"
  }
}

run "no_stripe_keys_means_payments_off" {
  command = apply

  assert {
    condition     = !contains(module.secrets.secret_names, "Stripe--SecretKey") && !contains(module.secrets.secret_names, "Stripe--WebhookSecret")
    error_message = "without payment keys no payment secret may exist"
  }
}

run "stripe_secret_key_without_webhook_secret_is_rejected" {
  command = plan

  variables {
    stripe_secret_key = "not-a-real-key"
  }

  expect_failures = [var.stripe_webhook_secret]
}

run "stripe_webhook_secret_without_secret_key_is_rejected" {
  command = plan

  variables {
    stripe_webhook_secret = "not-a-real-webhook-secret"
  }

  expect_failures = [var.stripe_webhook_secret]
}

# --- Message broker (US94, FR-403 to FR-405) --------------------------------------------------------

run "the_api_uses_rabbitmq_by_default" {
  command = apply

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Messaging__Transport__Type"] == ["RabbitMq"]
    error_message = "the API must receive Messaging__Transport__Type=RabbitMq by default"
  }
  assert {
    condition     = module.cloudamqp.instance_name == "birrapoint-prod-aws-amqp"
    error_message = "the CloudAMQP instance must be birrapoint-prod-aws-amqp: both clouds share the account, and teardown.ps1 checks the name"
  }
  assert {
    condition     = module.cloudamqp.plan == "lemur" && module.cloudamqp.region == "amazon-web-services::eu-central-1"
    error_message = "the instance must use the free plan and its default region"
  }
}

run "the_way_back_to_postgres_keeps_the_instance" {
  command = apply

  variables {
    messaging_transport = "Postgres"
  }

  assert {
    condition     = [for e in [for c in jsondecode(module.api.task_definition.container_definitions) : c if c.name == "api"][0].environment : e.value if e.name == "Messaging__Transport__Type"] == ["Postgres"] && module.cloudamqp.instance_name == "birrapoint-prod-aws-amqp"
    error_message = "messaging_transport must reach the API, and the instance must stay: it may still hold messages"
  }
}

run "the_plan_and_region_of_the_broker_are_settings" {
  command = plan

  variables {
    cloudamqp_plan   = "bunny-1"
    cloudamqp_region = "azure-arm::northeurope"
  }

  assert {
    condition     = module.cloudamqp.plan == "bunny-1" && module.cloudamqp.region == "azure-arm::northeurope"
    error_message = "cloudamqp_plan and cloudamqp_region must reach the instance"
  }
}

run "unknown_messaging_transport_is_rejected" {
  command = plan

  variables {
    messaging_transport = "Kafka"
  }

  expect_failures = [var.messaging_transport]
}

run "a_plan_of_another_broker_is_rejected" {
  command = plan

  variables {
    cloudamqp_plan = "lemming"
  }

  expect_failures = [var.cloudamqp_plan]
}

run "a_region_without_provider_is_rejected" {
  command = plan

  variables {
    cloudamqp_region = "eu-central-1"
  }

  expect_failures = [var.cloudamqp_region]
}

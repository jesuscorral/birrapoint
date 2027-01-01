locals {
  # Every deployed resource is named birrapoint-<environment>-<resource acronym> (ADR-0021); the
  # environment is lower-cased to match the Azure root's names.
  environment = lower(var.environment)
  name_prefix = "birrapoint-${local.environment}"

  # Provider default_tags (providers.tf): var.tags plus the environment, which always derives from
  # var.environment. infra/aws/scripts/teardown.ps1 selects a deployment's resources by exact name
  # AND application=birrapoint + environment=<environment>, so the sweep never touches another
  # application's (or another environment's) resources. It is still ONE BirraPoint environment per
  # AWS account and region: the generic secret names and the IAM role names would collide.
  default_tags = merge(var.tags, { environment = local.environment })
  names = {
    vpc      = "${local.name_prefix}-vpc"
    igw      = "${local.name_prefix}-igw"
    alb      = "${local.name_prefix}-alb"
    cluster  = "${local.name_prefix}-ecs"
    api      = "${local.name_prefix}-api"
    web      = "${local.name_prefix}-web"
    keycloak = "${local.name_prefix}-kc"
    # Cloud-specific: the Neon account is shared with the Azure root, whose project is
    # birrapoint-<environment>-neon. teardown.ps1 deletes only the id from the state, after checking
    # this name.
    neon_project = "${local.name_prefix}-aws-neon"
    # Same for the CloudAMQP account.
    cloudamqp_instance = "${local.name_prefix}-aws-amqp"
    # Cloud Map private DNS namespace: the web nginx reaches the API at api.<namespace>.
    namespace = "${local.name_prefix}.local"
  }

  # Public URLs are the CloudFront default domains (ADR-0023: no custom domain yet). They depend
  # only on the distributions, which depend only on the ALB, so the task definitions can embed
  # them without a dependency cycle.
  web_url      = "https://${module.cloudfront.domain_names["web"]}"
  keycloak_url = "https://${module.cloudfront.domain_names["keycloak"]}"
  # The API has no load balancer: only the web tasks' security group can reach it, by Cloud Map name.
  api_internal_url = "http://api.${local.names.namespace}:8080"

  # Image per component: "latest" -> birrapoint-<c>:latest, X.Y.Z -> birrapoint-<c>-release:X.Y.Z.
  image_versions = {
    api      = coalesce(var.api_version, var.release_version)
    web      = coalesce(var.web_version, var.release_version)
    keycloak = coalesce(var.keycloak_version, var.release_version)
  }
  images = {
    for component, version in local.image_versions :
    component => version == "latest" ? "docker.io/${var.image_namespace}/birrapoint-${component}:latest" : "docker.io/${var.image_namespace}/birrapoint-${component}-release:${version}"
  }

  # Pinned sidecar and init images. The init image comes from the public ECR mirror of Docker Hub
  # (no pull rate limit for the init step); daprd has no ECR mirror.
  daprd_image     = "docker.io/daprio/daprd:1.16.0"
  dapr_init_image = "public.ecr.aws/docker/library/busybox:1.37"
  dapr_http_port  = 3500
  dapr_grpc_port  = 50001

  # Dapr secret store component, written by the init container into a task-level volume that
  # daprd reads. No credentials in the metadata: the AWS SDK's default chain picks up the task role.
  dapr_component_yaml = <<-YAML
    apiVersion: dapr.io/v1alpha1
    kind: Component
    metadata:
      name: ${var.dapr_secret_store_name}
    spec:
      type: secretstores.aws.secretmanager
      version: v1
      metadata:
        - name: region
          value: ${var.region}
  YAML

  # Fargate task sizes (valid CPU/memory combinations). The daprd sidecar (~100 MiB) shares the
  # task's budget with the app.
  task_sizes = {
    api      = { cpu = 512, memory = 1024 }
    keycloak = { cpu = 1024, memory = 2048 }
    web      = { cpu = 256, memory = 512 }
  }
}

# Generated secrets: never in the repo or a tfvars file, only in (remote, encrypted) state and in
# Secrets Manager (module secrets).
resource "random_password" "keycloak_admin" {
  length  = 32
  special = false
}

resource "random_password" "api_admin_client_secret" {
  length  = 48
  special = false
}

# The ALB admits only CloudFront (security group), and forwards a request only when it carries one
# of these values in X-Origin-Verify (module alb): another CloudFront distribution, which shares the
# same origin-facing IP ranges, cannot reach the apps. One secret per distribution (module cloudfront).
resource "random_password" "origin_verify_web" {
  length  = 48
  special = false
}

resource "random_password" "origin_verify_keycloak" {
  length  = 48
  special = false
}

# Dedicated VPC, two public subnets, no NAT gateway (ADR-0023, R-21).
module "network" {
  source = "../../modules/network"

  name_prefix = local.name_prefix
  vpc_name    = local.names.vpc
  igw_name    = local.names.igw
}

# Production PostgreSQL on Neon (R-18/FR-047), shared by both clouds.
module "neon" {
  source = "../../../shared/modules/neon"

  project_name              = local.names.neon_project
  region                    = var.neon_region
  history_retention_seconds = var.neon_history_retention_seconds
  org_id                    = var.neon_org_id
}

# Message broker on CloudAMQP (FR-403, ADR-0059), shared by both clouds. It exists also with
# messaging_transport = "Postgres": going back must not delete messages that still wait in it.
module "cloudamqp" {
  source = "../../../shared/modules/cloudamqp"

  name   = local.names.cloudamqp_instance
  plan   = var.cloudamqp_plan
  region = var.cloudamqp_region
}

locals {
  origin_verify_secrets = {
    web      = random_password.origin_verify_web.result
    keycloak = random_password.origin_verify_keycloak.result
  }
}

module "alb" {
  source = "../../modules/alb"

  name                  = local.names.alb
  name_prefix           = local.name_prefix
  vpc_id                = module.network.vpc_id
  subnet_ids            = module.network.public_subnet_ids
  security_group_id     = module.network.security_group_ids["alb"]
  origin_verify_secrets = local.origin_verify_secrets
}

module "cloudfront" {
  source = "../../modules/cloudfront"

  name_prefix           = local.name_prefix
  web_comment           = local.names.web
  keycloak_comment      = local.names.keycloak
  alb_dns_name          = module.alb.dns_name
  origin_verify_header  = module.alb.origin_verify_header
  origin_verify_secrets = local.origin_verify_secrets
}

module "ecs_cluster" {
  source = "../../modules/ecs-cluster"

  name           = local.names.cluster
  environment    = local.environment
  vpc_id         = module.network.vpc_id
  namespace_name = local.names.namespace
  services       = ["api", "web", "keycloak"]
}

module "secrets" {
  source = "../../modules/secrets"

  name_prefix             = local.name_prefix
  log_group_arns          = module.ecs_cluster.log_group_arns
  api_db_pooled           = module.neon.api_db_pooled
  api_db_direct           = module.neon.api_db_direct
  rabbitmq_url            = module.cloudamqp.url
  api_admin_client_secret = random_password.api_admin_client_secret.result
  keycloak_db_password    = module.neon.keycloak_role_password
  keycloak_admin_password = random_password.keycloak_admin.result
  smtp_password           = var.smtp_password
  stripe_secret_key       = var.stripe_secret_key
  stripe_webhook_secret   = var.stripe_webhook_secret
  dockerhub_username      = var.dockerhub_username
  dockerhub_token         = var.dockerhub_token
}

# The three ECS Fargate services (FR-046, ADR-0023). The images carry no configuration or secrets
# (FR-043): configuration arrives as environment variables, secrets are read from Secrets Manager
# through a Dapr sidecar with the service's IAM task role (module secrets).

# --- Backend API: no load balancer, reached by the web tasks through Cloud Map ---------------------

module "api" {
  source = "../../modules/ecs-service"

  name                              = local.names.api
  cluster_id                        = module.ecs_cluster.id
  cpu                               = local.task_sizes.api.cpu
  memory                            = local.task_sizes.api.memory
  execution_role_arn                = module.secrets.execution_role_arn
  task_role_arn                     = module.secrets.task_role_arns["api"]
  repository_credentials_secret_arn = module.secrets.dockerhub_secret_arn
  region                            = var.region
  log_group_name                    = module.ecs_cluster.log_group_names["api"]
  subnet_ids                        = module.network.public_subnet_ids
  security_group_ids                = [module.network.security_group_ids["api"]]

  # The first task must find its secrets.
  wait_for = concat(module.secrets.secret_version_ids, module.secrets.task_policy_ids, [module.secrets.execution_policy_id])

  container_name  = "api"
  image           = local.images.api
  container_ports = [8080]

  # Exactly one task, and never two at once (0% minimum healthy / 100% maximum): SignalR has no
  # backplane and the DispatchJob worker is designed for a single consumer (R-06), so this
  # service does not scale out and a deployment stops the old task before starting the new one.
  desired_count                      = 1
  deployment_minimum_healthy_percent = 0
  deployment_maximum_percent         = 100

  service_discovery = {
    registry_arn = module.ecs_cluster.api_registry_arn
  }

  dapr = {
    app_id         = local.names.api
    component_yaml = local.dapr_component_yaml
    daprd_image    = local.daprd_image
    init_image     = local.dapr_init_image
    http_port      = local.dapr_http_port
    grpc_port      = local.dapr_grpc_port
  }

  environment = {
    ASPNETCORE_ENVIRONMENT = "Production"
    # Keeps the telemetry service.name stable across the host project rename (ADR-0044).
    OTEL_SERVICE_NAME                         = "BirraPoint.Api"
    Dapr__SecretStore                         = var.dapr_secret_store_name
    DAPR_HTTP_PORT                            = tostring(local.dapr_http_port)
    DAPR_GRPC_PORT                            = tostring(local.dapr_grpc_port)
    Database__MigrateOnStartup                = "true"
    Keycloak__Authority                       = "${local.keycloak_url}/realms/birrapoint"
    Keycloak__ApiAudience                     = "birrapoint-api"
    Keycloak__AdminClientId                   = "birrapoint-api-admin"
    Messaging__Transport__Type                = var.messaging_transport
    Messaging__Transport__PollingInterval     = var.messaging_poll_interval
    Messaging__Outbox__QueryDelay             = var.messaging_outbox_query_delay
    Messaging__Transport__MaintenanceInterval = var.messaging_maintenance_interval
    Smtp__Host                                = var.smtp_host
    Smtp__Port                                = tostring(var.smtp_port)
    Smtp__Username                            = var.smtp_username
    Smtp__UseStartTls                         = tostring(var.smtp_use_starttls)
    Smtp__From                                = "BirraPoint <${var.smtp_from_address}>"
    Frontend__BaseUrl                         = local.web_url
    # Proxies that append to X-Forwarded-For before the request reaches the API: CloudFront, ALB,
    # nginx. The anonymous rate limit keys on the visitor's address (FR-192).
    ForwardedHeaders__ClientIpHops = "3"
  }
}

# --- Keycloak: behind the ALB for login flows (R-19) ---------------------------------------------

module "keycloak" {
  source = "../../modules/ecs-service"

  name                              = local.names.keycloak
  cluster_id                        = module.ecs_cluster.id
  cpu                               = local.task_sizes.keycloak.cpu
  memory                            = local.task_sizes.keycloak.memory
  execution_role_arn                = module.secrets.execution_role_arn
  task_role_arn                     = module.secrets.task_role_arns["keycloak"]
  repository_credentials_secret_arn = module.secrets.dockerhub_secret_arn
  region                            = var.region
  log_group_name                    = module.ecs_cluster.log_group_names["keycloak"]
  subnet_ids                        = module.network.public_subnet_ids
  security_group_ids                = [module.network.security_group_ids["keycloak"]]

  # The first task must find its secrets, and the listener rule must exist before the service
  # attaches to the target group.
  wait_for = concat(module.secrets.secret_version_ids, module.secrets.task_policy_ids, [module.secrets.execution_policy_id, module.alb.keycloak_listener_rule_arn])

  # The image's entrypoint (infra/keycloak/dapr-secrets) loads the secrets listed in DAPR_SECRETS
  # from the Dapr secret store into Keycloak's environment before starting it. No container
  # health check: the image has no curl; the ALB checks /health/live on the management port.
  container_name  = "keycloak"
  image           = local.images.keycloak
  container_ports = [8080, 9000]

  # One task, never two at once (0% minimum healthy / 100% maximum): KC_CACHE=local means no
  # clustering, so overlapping tasks would hold separate caches (ADR-0025). A deployment stops the
  # old task before starting the new one: a short Keycloak outage, so deploy outside live events.
  desired_count                      = 1
  deployment_minimum_healthy_percent = 0
  deployment_maximum_percent         = 100

  # First start imports the realm and creates Keycloak's schema on Neon: allow it time before
  # the ALB health check can fail the task.
  health_check_grace_period_seconds = 600

  load_balancer = {
    target_group_arn = module.alb.target_group_arns["keycloak"]
    container_port   = 8080
  }

  dapr = {
    app_id         = local.names.keycloak
    component_yaml = local.dapr_component_yaml
    daprd_image    = local.daprd_image
    init_image     = local.dapr_init_image
    http_port      = local.dapr_http_port
    grpc_port      = local.dapr_grpc_port
  }

  environment = {
    KC_DB_URL      = module.neon.keycloak_jdbc_url
    KC_DB_USERNAME = module.neon.keycloak_role_name
    KC_HOSTNAME    = local.keycloak_url
    # TLS terminates at CloudFront; the ALB then speaks plain HTTP and overwrites
    # X-Forwarded-Proto, so Keycloak trusts the standard Forwarded header CloudFront adds.
    KC_HTTP_ENABLED             = "true"
    KC_PROXY_HEADERS            = "forwarded"
    KC_BOOTSTRAP_ADMIN_USERNAME = "admin"
    # Seconds between Keycloak's housekeeping tasks (default 900); each run wakes Neon (ADR-0025).
    KC_SPI_SCHEDULED_INTERVAL = "21600"
    # ${VAR:default} placeholders in the imported realm (infra/keycloak/birrapoint-realm.json).
    SPA_URL       = local.web_url
    SMTP_HOST     = var.smtp_host
    SMTP_PORT     = tostring(var.smtp_port)
    SMTP_FROM     = var.smtp_from_address
    SMTP_AUTH     = tostring(var.smtp_username != "")
    SMTP_STARTTLS = tostring(var.smtp_use_starttls)
    SMTP_USER     = var.smtp_username
    # Secrets: environment variable = secret name, read through Dapr at container start.
    DAPR_SECRET_STORE = var.dapr_secret_store_name
    DAPR_HTTP_PORT    = tostring(local.dapr_http_port)
    DAPR_SECRETS      = join(",", [for env, secret in module.secrets.keycloak_secret_env : "${env}=${secret}"])
    # Below the ALB health check grace period, so a store that stays unreadable fails the task
    # cleanly instead of the service killing Keycloak mid-boot.
    DAPR_SECRETS_TIMEOUT_SECONDS = "180"
  }
}

# --- Frontend: nginx serves the PWA and proxies /api + /hubs to the API ----------------------------

module "web" {
  source = "../../modules/ecs-service"

  name                              = local.names.web
  cluster_id                        = module.ecs_cluster.id
  cpu                               = local.task_sizes.web.cpu
  memory                            = local.task_sizes.web.memory
  execution_role_arn                = module.secrets.execution_role_arn
  repository_credentials_secret_arn = module.secrets.dockerhub_secret_arn
  region                            = var.region
  log_group_name                    = module.ecs_cluster.log_group_names["web"]
  subnet_ids                        = module.network.public_subnet_ids
  security_group_ids                = [module.network.security_group_ids["web"]]

  # The listener rule must exist before the service attaches to the target group.
  wait_for = [module.secrets.execution_policy_id, module.alb.web_listener_rule_arn]

  # No task role: the web reads no secrets, so it has no Dapr sidecar either.
  container_name  = "web"
  image           = local.images.web
  container_ports = [8080]
  desired_count   = var.web_min_replicas

  load_balancer = {
    target_group_arn = module.alb.target_group_arns["web"]
    container_port   = 8080
  }

  environment = {
    API_UPSTREAM = local.api_internal_url
    KEYCLOAK_URL = local.keycloak_url
    # NGINX_LOCAL_RESOLVERS is derived by the image (NGINX_ENTRYPOINT_LOCAL_RESOLVERS=1) from
    # /etc/resolv.conf, which on Fargate is the VPC resolver: it resolves the Cloud Map name.
  }
}

# Wiring of every sensitive value of the prod environment root (Principle VII): each secret reaches its
# destination from its own source. In a file of its own because `override_resource` values on the
# generated passwords only apply while they are planned: a state left by an `apply` run of
# plan.tftest.hcl would shadow them. Every provider is mocked:
#   terraform -chdir=infra/aws/environments/prod init -backend=false && terraform -chdir=infra/aws/environments/prod test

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

# Every secret value reaches its destination from its own source. Distinct known values per source,
# so a swap between two inputs of a module (pooled and direct connection string, the two origin
# secrets, the two generated passwords) fails an assertion below.
run "each_secret_receives_its_own_source" {
  command = plan

  variables {
    smtp_password         = "smtp-source"
    stripe_secret_key     = "stripe-key-source"
    stripe_webhook_secret = "stripe-webhook-source"
    dockerhub_username    = "hub-source-user"
    dockerhub_token       = "hub-source-token"
  }

  override_module {
    target = module.neon
    outputs = {
      project_id             = "neon-project"
      project_name           = "birrapoint-prod-aws-neon"
      api_db_pooled          = "neon-pooled"
      api_db_direct          = "neon-direct"
      keycloak_jdbc_url      = "jdbc:postgresql://example/keycloak"
      keycloak_role_name     = "keycloak"
      keycloak_role_password = "neon-keycloak-role"
      org_id                 = null
    }
  }
  override_module {
    target = module.cloudamqp
    outputs = {
      instance_id   = "1234"
      instance_name = "birrapoint-prod-aws-amqp"
      url           = "amqps://broker-source"
    }
  }
  override_resource {
    target          = random_password.keycloak_admin
    override_during = plan
    values = {
      result = "random-keycloak-admin"
    }
  }
  override_resource {
    target          = random_password.api_admin_client_secret
    override_during = plan
    values = {
      result = "random-api-admin-client"
    }
  }
  override_resource {
    target          = random_password.origin_verify_web
    override_during = plan
    values = {
      result = "random-origin-web"
    }
  }
  override_resource {
    target          = random_password.origin_verify_keycloak
    override_during = plan
    values = {
      result = "random-origin-keycloak"
    }
  }

  assert {
    condition     = nonsensitive(module.secrets.secret_values["ConnectionStrings--db"]) == "neon-pooled"
    error_message = "ConnectionStrings--db must hold the pooled connection string"
  }
  assert {
    condition     = nonsensitive(module.secrets.secret_values["ConnectionStrings--dbDirect"]) == "neon-direct"
    error_message = "ConnectionStrings--dbDirect must hold the direct connection string"
  }
  assert {
    condition     = nonsensitive(module.secrets.secret_values["ConnectionStrings--rabbitmq"]) == "amqps://broker-source"
    error_message = "ConnectionStrings--rabbitmq must hold the address of the CloudAMQP instance"
  }
  assert {
    condition     = nonsensitive(module.secrets.secret_values["Keycloak--AdminClientSecret"]) == "random-api-admin-client"
    error_message = "Keycloak--AdminClientSecret must hold the generated admin client secret, not the bootstrap admin password"
  }
  assert {
    condition     = nonsensitive(module.secrets.secret_values["keycloak-bootstrap-admin-password"]) == "random-keycloak-admin"
    error_message = "keycloak-bootstrap-admin-password must hold the generated bootstrap admin password"
  }
  assert {
    condition     = nonsensitive(module.secrets.secret_values["keycloak-db-password"]) == "neon-keycloak-role"
    error_message = "keycloak-db-password must hold the Keycloak database role password"
  }
  assert {
    condition     = nonsensitive(module.secrets.secret_values["Smtp--Password"]) == "smtp-source"
    error_message = "Smtp--Password must hold smtp_password"
  }
  assert {
    condition     = nonsensitive(module.secrets.secret_values["Stripe--SecretKey"]) == "stripe-key-source" && nonsensitive(module.secrets.secret_values["Stripe--WebhookSecret"]) == "stripe-webhook-source"
    error_message = "each payment secret must hold its own variable"
  }
  assert {
    condition     = jsondecode(nonsensitive(module.secrets.dockerhub_secret_string)) == { username = "hub-source-user", password = "hub-source-token" }
    error_message = "the Docker Hub secret must hold dockerhub_username and dockerhub_token"
  }
  assert {
    condition     = nonsensitive(module.alb.origin_verify_values.web) == toset(["random-origin-web"]) && nonsensitive(module.alb.origin_verify_values.keycloak) == toset(["random-origin-keycloak"])
    error_message = "each ALB rule must require its own origin secret"
  }
  assert {
    condition     = nonsensitive(module.cloudfront.origin_verify_values.web) == ["random-origin-web"] && nonsensitive(module.cloudfront.origin_verify_values.keycloak) == ["random-origin-keycloak"]
    error_message = "each distribution must send its own origin secret"
  }
}

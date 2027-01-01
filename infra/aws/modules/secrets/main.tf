# Secrets (ADR-0023, same mechanism as ADR-0021): every application secret lives in AWS Secrets
# Manager. The API and Keycloak read them at runtime through a Dapr sidecar
# (secretstores.aws.secretmanager, ecs-service module) authenticated with their own IAM task role,
# which can read only the secrets that service uses; no task receives a secret as a setting. The web
# tasks read none and have no task role. Only the optional Docker Hub pull credentials are read by
# ECS itself (task execution role): the platform needs them before any container - and so any
# sidecar - can start.
#
# Secret names are the exact names the apps ask Dapr for (the component has no name prefix
# option), so they are not environment-qualified: ONE ENVIRONMENT PER AWS ACCOUNT AND REGION.
# recovery_window_in_days = 0 deletes secrets immediately on destroy, so a redeploy can reuse the
# names (a pending-deletion secret would block them); every value is rewritten by Terraform.

locals {
  # Whether an SMTP password exists is not itself a secret (only the value is), and resource
  # count/for_each cannot take sensitive values.
  has_smtp_password = nonsensitive(var.smtp_password != "")
  # Same for the payment secrets (FR-212); the environment root refuses one without the other.
  has_stripe_secret_key     = nonsensitive(var.stripe_secret_key != "")
  has_stripe_webhook_secret = nonsensitive(var.stripe_webhook_secret != "")
  stripe_secret_names = concat(
    local.has_stripe_secret_key ? ["Stripe--SecretKey"] : [],
    local.has_stripe_webhook_secret ? ["Stripe--WebhookSecret"] : [],
  )

  # Same names as the Azure Key Vault ("--" stands for the ':' configuration separator, see
  # src/BirraPoint.Host/Extensions/BirraPointSecrets.cs); Keycloak's are mapped to its
  # environment variables by DAPR_SECRETS (built by the caller from keycloak_secret_env below). The
  # Keycloak admin-client secret is shared: the API authenticates with the same value Keycloak's
  # realm import sets.
  secret_names = concat(
    [
      "ConnectionStrings--db",
      "ConnectionStrings--dbDirect",
      "ConnectionStrings--rabbitmq",
      "Keycloak--AdminClientSecret",
      "keycloak-db-password",
      "keycloak-bootstrap-admin-password",
    ],
    # Stored only when a password is configured (a relay without authentication has none).
    local.has_smtp_password ? ["Smtp--Password"] : [],
    local.stripe_secret_names,
  )

  secret_values = {
    "ConnectionStrings--db"             = var.api_db_pooled
    "ConnectionStrings--dbDirect"       = var.api_db_direct
    "ConnectionStrings--rabbitmq"       = var.rabbitmq_url
    "Keycloak--AdminClientSecret"       = var.api_admin_client_secret
    "keycloak-db-password"              = var.keycloak_db_password
    "keycloak-bootstrap-admin-password" = var.keycloak_admin_password
    "Smtp--Password"                    = var.smtp_password
    "Stripe--SecretKey"                 = var.stripe_secret_key
    "Stripe--WebhookSecret"             = var.stripe_webhook_secret
  }

  # Keycloak environment variable -> secret name (loaded by the image's entrypoint).
  keycloak_secret_env = merge(
    {
      KC_DB_PASSWORD              = "keycloak-db-password"
      KC_BOOTSTRAP_ADMIN_PASSWORD = "keycloak-bootstrap-admin-password"
      API_ADMIN_CLIENT_SECRET     = "Keycloak--AdminClientSecret"
    },
    local.has_smtp_password ? { SMTP_PASSWORD = "Smtp--Password" } : {},
  )

  # Least privilege: each task role reads exactly the secrets its service uses. The API's list
  # must match BirraPointSecrets.cs.
  app_secret_names = {
    api = concat(
      ["ConnectionStrings--db", "ConnectionStrings--dbDirect", "ConnectionStrings--rabbitmq", "Keycloak--AdminClientSecret"],
      local.has_smtp_password ? ["Smtp--Password"] : [],
      local.stripe_secret_names,
    )
    keycloak = values(local.keycloak_secret_env)
  }
}

resource "aws_secretsmanager_secret" "app" {
  for_each = toset(local.secret_names)

  name                    = each.key
  recovery_window_in_days = 0
}

resource "aws_secretsmanager_secret_version" "app" {
  for_each = aws_secretsmanager_secret.app

  secret_id     = each.value.id
  secret_string = local.secret_values[each.key]
}

# Docker Hub pull credentials (always configured), in the format ECS expects.
resource "aws_secretsmanager_secret" "dockerhub" {
  name                    = "${var.name_prefix}-dockerhub"
  recovery_window_in_days = 0
}

resource "aws_secretsmanager_secret_version" "dockerhub" {
  secret_id = aws_secretsmanager_secret.dockerhub.id
  secret_string = jsonencode({
    username = var.dockerhub_username
    password = var.dockerhub_token
  })
}

# --- IAM ----------------------------------------------------------------------------------------

locals {
  ecs_tasks_assume_role_policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect    = "Allow"
      Action    = "sts:AssumeRole"
      Principal = { Service = "ecs-tasks.amazonaws.com" }
    }]
  })
}

# Task execution role: what ECS itself needs to start the tasks - write the log streams and
# read the Docker Hub credentials. No other secret.
resource "aws_iam_role" "execution" {
  name               = "${var.name_prefix}-ecs-exec"
  assume_role_policy = local.ecs_tasks_assume_role_policy
}

resource "aws_iam_role_policy" "execution" {
  name = "logs-and-registry"
  role = aws_iam_role.execution.id

  policy = jsonencode({
    Version = "2012-10-17"
    Statement = concat(
      [{
        Effect   = "Allow"
        Action   = ["logs:CreateLogStream", "logs:PutLogEvents"]
        Resource = [for arn in var.log_group_arns : "${arn}:*"]
      }],
      [{
        Effect   = "Allow"
        Action   = ["secretsmanager:GetSecretValue"]
        Resource = [aws_secretsmanager_secret.dockerhub.arn]
      }],
    )
  })
}

# Task roles (API and Keycloak only; the web has none): GetSecretValue on the service's own
# secrets, by ARN. Dapr's Secrets Manager store reads a secret with GetSecretValue only.
resource "aws_iam_role" "task" {
  for_each = local.app_secret_names

  name               = "${var.name_prefix}-${each.key == "keycloak" ? "kc" : each.key}-task"
  assume_role_policy = local.ecs_tasks_assume_role_policy
}

resource "aws_iam_role_policy" "task_secrets" {
  for_each = local.app_secret_names

  name = "read-own-secrets"
  role = aws_iam_role.task[each.key].id

  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect   = "Allow"
      Action   = ["secretsmanager:GetSecretValue"]
      Resource = [for name in each.value : aws_secretsmanager_secret.app[name].arn]
    }]
  })
}

# Plan/apply-level tests of the secrets module (FR-113, ADR-0023): the Secrets Manager secrets, the
# Docker Hub pull credentials and the execution and task roles with least-privilege access. The
# provider is mocked, so no credentials are needed:
#   terraform -chdir=infra/aws/modules/secrets init -backend=false && terraform -chdir=infra/aws/modules/secrets test
# Tests that read policy documents built from other resources' ARNs use `command = apply` (against
# the mocks): ARNs are unknown during a plain plan.

mock_provider "aws" {
  # Provider-side validation rejects the random strings mocks generate for ARN attributes that
  # other resources consume. (Secret ARNs are only embedded in JSON policies, so they stay
  # distinct per secret.)
  mock_resource "aws_iam_role" {
    defaults = {
      arn = "arn:aws:iam::111111111111:role/birrapoint-prod-role"
    }
  }
}

variables {
  name_prefix = "birrapoint-prod"
  log_group_arns = {
    api      = "arn:aws:logs:eu-central-1:111111111111:log-group:/birrapoint/prod/api"
    keycloak = "arn:aws:logs:eu-central-1:111111111111:log-group:/birrapoint/prod/keycloak"
    web      = "arn:aws:logs:eu-central-1:111111111111:log-group:/birrapoint/prod/web"
  }
  api_db_pooled           = "source-pooled"
  api_db_direct           = "source-direct"
  rabbitmq_url            = "source-rabbitmq"
  api_admin_client_secret = "source-api-admin-client"
  keycloak_db_password    = "source-keycloak-db"
  keycloak_admin_password = "source-keycloak-admin"
  smtp_password           = "source-smtp"
  dockerhub_username      = "hubuser"
  dockerhub_token         = "dckr_pat_fake"
}

run "secrets_are_purged_immediately_on_destroy" {
  command = plan

  assert {
    condition     = length(aws_secretsmanager_secret.app) >= 5 && alltrue([for s in aws_secretsmanager_secret.app : s.recovery_window_in_days == 0])
    error_message = "every application secret must have recovery_window_in_days = 0"
  }
  assert {
    condition     = contains(keys(aws_secretsmanager_secret.app), "ConnectionStrings--db") && contains(keys(aws_secretsmanager_secret.app), "Keycloak--AdminClientSecret") && contains(keys(aws_secretsmanager_secret.app), "keycloak-bootstrap-admin-password")
    error_message = "the secrets the apps ask Dapr for must exist under their exact names"
  }
}

run "optional_smtp_password_secret" {
  command = plan

  variables {
    smtp_password = ""
  }

  assert {
    condition     = !contains(keys(aws_secretsmanager_secret.app), "Smtp--Password")
    error_message = "no SMTP password, no secret"
  }
}

run "each_secret_holds_its_own_input" {
  command = plan

  assert {
    condition     = nonsensitive(aws_secretsmanager_secret_version.app["ConnectionStrings--db"].secret_string) == "source-pooled" && nonsensitive(aws_secretsmanager_secret_version.app["ConnectionStrings--dbDirect"].secret_string) == "source-direct" && nonsensitive(aws_secretsmanager_secret_version.app["ConnectionStrings--rabbitmq"].secret_string) == "source-rabbitmq"
    error_message = "the pooled and direct connection strings and the broker address must not be swapped"
  }
  assert {
    condition     = nonsensitive(aws_secretsmanager_secret_version.app["Keycloak--AdminClientSecret"].secret_string) == "source-api-admin-client" && nonsensitive(aws_secretsmanager_secret_version.app["keycloak-bootstrap-admin-password"].secret_string) == "source-keycloak-admin"
    error_message = "the admin client secret and the bootstrap admin password must not be swapped"
  }
  assert {
    condition     = nonsensitive(aws_secretsmanager_secret_version.app["keycloak-db-password"].secret_string) == "source-keycloak-db" && nonsensitive(aws_secretsmanager_secret_version.app["Smtp--Password"].secret_string) == "source-smtp"
    error_message = "the Keycloak database password and the SMTP password must hold their own inputs"
  }
  assert {
    condition     = jsondecode(nonsensitive(aws_secretsmanager_secret_version.dockerhub.secret_string)) == { username = "hubuser", password = "dckr_pat_fake" }
    error_message = "the Docker Hub secret must hold the username and the token in the format ECS expects"
  }
}

run "dockerhub_secret_is_always_created" {
  command = plan

  assert {
    condition     = aws_secretsmanager_secret.dockerhub.recovery_window_in_days == 0 && aws_secretsmanager_secret.dockerhub.name == "birrapoint-prod-dockerhub"
    error_message = "the Docker Hub credentials secret is always created, purged immediately on destroy"
  }
}

run "task_roles_read_only_their_own_secrets" {
  command = apply

  # Literal sets: BirraPointSecrets.cs (API) and infra/azure/modules/key-vault/main.tf (Keycloak).
  assert {
    condition     = toset(local.app_secret_names.api) == toset(["ConnectionStrings--db", "ConnectionStrings--dbDirect", "ConnectionStrings--rabbitmq", "Keycloak--AdminClientSecret", "Smtp--Password"])
    error_message = "the API reads exactly the secrets BirraPointSecrets.cs asks for"
  }
  assert {
    condition     = toset(local.app_secret_names.keycloak) == toset(["keycloak-db-password", "keycloak-bootstrap-admin-password", "Keycloak--AdminClientSecret", "Smtp--Password"])
    error_message = "Keycloak reads exactly the secrets its DAPR_SECRETS mapping lists"
  }
  assert {
    condition     = toset(jsondecode(aws_iam_role_policy.task_secrets["api"].policy).Statement[0].Resource) == toset([for n in ["ConnectionStrings--db", "ConnectionStrings--dbDirect", "ConnectionStrings--rabbitmq", "Keycloak--AdminClientSecret", "Smtp--Password"] : aws_secretsmanager_secret.app[n].arn])
    error_message = "the API role must reference exactly the API's secrets"
  }
  assert {
    condition     = toset(jsondecode(aws_iam_role_policy.task_secrets["keycloak"].policy).Statement[0].Resource) == toset([for n in ["keycloak-db-password", "keycloak-bootstrap-admin-password", "Keycloak--AdminClientSecret", "Smtp--Password"] : aws_secretsmanager_secret.app[n].arn])
    error_message = "the Keycloak role must reference exactly Keycloak's secrets"
  }
  assert {
    condition     = jsondecode(aws_iam_role_policy.task_secrets["api"].policy).Statement[0].Action == ["secretsmanager:GetSecretValue"]
    error_message = "task roles may only GetSecretValue"
  }
  assert {
    condition     = !contains(local.app_secret_names.api, "keycloak-db-password") && !contains(local.app_secret_names.keycloak, "ConnectionStrings--db")
    error_message = "the API and Keycloak must not read each other's secrets"
  }
  assert {
    condition     = !contains(keys(aws_iam_role_policy.task_secrets), "web") && !contains(keys(aws_iam_role.task), "web")
    error_message = "the web task has no role and so no secret access"
  }
  assert {
    condition     = alltrue([for k, p in aws_iam_role_policy.task_secrets : alltrue([for r in jsondecode(p.policy).Statement[0].Resource : r != "*"])])
    error_message = "no wildcard resources in the secret policies"
  }
  assert {
    condition     = output.keycloak_secret_env == { API_ADMIN_CLIENT_SECRET = "Keycloak--AdminClientSecret", KC_BOOTSTRAP_ADMIN_PASSWORD = "keycloak-bootstrap-admin-password", KC_DB_PASSWORD = "keycloak-db-password", SMTP_PASSWORD = "Smtp--Password" }
    error_message = "the module must expose the Keycloak environment variable -> secret mapping its DAPR_SECRETS is built from"
  }
}

run "task_roles_without_smtp_password" {
  command = apply

  variables {
    smtp_password = ""
  }

  assert {
    condition     = toset(local.app_secret_names.api) == toset(["ConnectionStrings--db", "ConnectionStrings--dbDirect", "ConnectionStrings--rabbitmq", "Keycloak--AdminClientSecret"])
    error_message = "without an SMTP password the API reads four secrets"
  }
  assert {
    condition     = toset(local.app_secret_names.keycloak) == toset(["keycloak-db-password", "keycloak-bootstrap-admin-password", "Keycloak--AdminClientSecret"])
    error_message = "without an SMTP password Keycloak reads three secrets"
  }
  assert {
    condition     = length(jsondecode(aws_iam_role_policy.task_secrets["api"].policy).Statement[0].Resource) == 4 && length(jsondecode(aws_iam_role_policy.task_secrets["keycloak"].policy).Statement[0].Resource) == 3
    error_message = "the policies must not reference a missing Smtp--Password secret"
  }
  assert {
    condition     = !contains(keys(output.keycloak_secret_env), "SMTP_PASSWORD")
    error_message = "the Keycloak secret mapping must omit SMTP_PASSWORD when there is no password"
  }
}

run "execution_role_reads_the_dockerhub_secret" {
  command = apply

  assert {
    condition = anytrue([for s in jsondecode(aws_iam_role_policy.execution.policy).Statement :
      contains(s.Action, "secretsmanager:GetSecretValue") && contains(s.Resource, aws_secretsmanager_secret.dockerhub.arn)
    ])
    error_message = "the ECS execution role must be allowed secretsmanager:GetSecretValue on the Docker Hub secret ARN"
  }
  assert {
    condition     = anytrue([for s in jsondecode(aws_iam_role_policy.execution.policy).Statement : toset(s.Action) == toset(["logs:CreateLogStream", "logs:PutLogEvents"]) && toset(s.Resource) == toset([for arn in values(var.log_group_arns) : "${arn}:*"])])
    error_message = "the execution role may write only the log streams of the service log groups"
  }
}

run "role_names_follow_the_convention" {
  command = plan

  assert {
    condition     = aws_iam_role.execution.name == "birrapoint-prod-ecs-exec" && aws_iam_role.task["api"].name == "birrapoint-prod-api-task" && aws_iam_role.task["keycloak"].name == "birrapoint-prod-kc-task"
    error_message = "roles must be birrapoint-prod-ecs-exec/-api-task/-kc-task"
  }
}

# US53, FR-212: the payment secrets are optional, and only the API reads them.
run "stripe_secrets_are_stored_and_readable_only_by_the_api" {
  command = apply

  variables {
    stripe_secret_key     = "not-a-real-key"
    stripe_webhook_secret = "not-a-real-webhook-secret"
  }

  assert {
    condition     = nonsensitive(aws_secretsmanager_secret_version.app["Stripe--SecretKey"].secret_string) == "not-a-real-key" && nonsensitive(aws_secretsmanager_secret_version.app["Stripe--WebhookSecret"].secret_string) == "not-a-real-webhook-secret"
    error_message = "each payment secret must be stored under its name with its own value"
  }
  assert {
    condition     = toset(jsondecode(aws_iam_role_policy.task_secrets["api"].policy).Statement[0].Resource) == toset([for n in ["ConnectionStrings--db", "ConnectionStrings--dbDirect", "ConnectionStrings--rabbitmq", "Keycloak--AdminClientSecret", "Smtp--Password", "Stripe--SecretKey", "Stripe--WebhookSecret"] : aws_secretsmanager_secret.app[n].arn])
    error_message = "the API role must reference the payment secrets"
  }
  assert {
    condition     = toset(local.app_secret_names.keycloak) == toset(["keycloak-db-password", "keycloak-bootstrap-admin-password", "Keycloak--AdminClientSecret", "Smtp--Password"]) && !anytrue([for name in values(output.keycloak_secret_env) : startswith(name, "Stripe")])
    error_message = "Keycloak must neither be granted nor load a payment secret"
  }
  assert {
    condition     = !strcontains(aws_iam_role_policy.execution.policy, aws_secretsmanager_secret.app["Stripe--SecretKey"].arn) && !strcontains(aws_iam_role_policy.execution.policy, aws_secretsmanager_secret.app["Stripe--WebhookSecret"].arn)
    error_message = "the ECS execution role must not read the payment secrets"
  }
}

run "no_stripe_secrets_by_default" {
  command = apply

  assert {
    condition     = !contains(keys(aws_secretsmanager_secret.app), "Stripe--SecretKey") && !contains(keys(aws_secretsmanager_secret.app), "Stripe--WebhookSecret")
    error_message = "without payment keys no payment secret may exist"
  }
  assert {
    condition     = !anytrue([for n in local.app_secret_names.api : startswith(n, "Stripe")])
    error_message = "without payment keys the API role must not mention them"
  }
}

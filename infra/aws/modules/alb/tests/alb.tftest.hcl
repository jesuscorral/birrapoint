# Plan-level tests of the ALB module (FR-113): listener, forwarding rules guarded by the origin
# header, target groups and their health checks. The provider is mocked:
#   terraform -chdir=infra/aws/modules/alb init -backend=false && terraform -chdir=infra/aws/modules/alb test

mock_provider "aws" {
  # Provider-side validation rejects the random strings mocks generate for ARN attributes that
  # other resources consume.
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
}

variables {
  name              = "birrapoint-prod-alb"
  name_prefix       = "birrapoint-prod"
  vpc_id            = "vpc-0123456789abcdef0"
  subnet_ids        = ["subnet-0a", "subnet-0b"]
  security_group_id = "sg-0123456789abcdef0"
  origin_verify_secrets = {
    web      = "origin-secret-web"
    keycloak = "origin-secret-keycloak"
  }
}

run "names_follow_the_convention" {
  command = plan

  assert {
    condition     = aws_lb.main.name == "birrapoint-prod-alb" && aws_lb_target_group.web.name == "birrapoint-prod-web-tg" && aws_lb_target_group.keycloak.name == "birrapoint-prod-kc-tg"
    error_message = "the ALB and its target groups must be birrapoint-prod-alb/-web-tg/-kc-tg"
  }
  assert {
    condition     = aws_lb.main.internal == false && aws_lb.main.idle_timeout == 3600
    error_message = "the ALB is internet-facing (only CloudFront reaches it, by security group) with an idle timeout long enough for SignalR"
  }
}

run "listener_refuses_requests_without_the_origin_header" {
  command = plan

  assert {
    condition     = aws_lb_listener.http.default_action[0].type == "fixed-response" && aws_lb_listener.http.default_action[0].fixed_response[0].status_code == "403"
    error_message = "the listener's default action must be a fixed 403"
  }
  assert {
    condition     = aws_lb_listener.http.port == 80
    error_message = "the ALB listens on HTTP/80 (TLS ends at CloudFront)"
  }
  assert {
    condition     = one(one(aws_lb_listener_rule.web.condition).http_header).http_header_name == "X-Origin-Verify" && one(one(aws_lb_listener_rule.keycloak.condition).http_header).http_header_name == "X-Origin-Verify"
    error_message = "both forwarding rules must require the secret origin header"
  }
}

run "each_rule_requires_its_own_origin_secret" {
  command = plan

  assert {
    condition     = nonsensitive(one(one(aws_lb_listener_rule.web.condition).http_header).values) == toset(["origin-secret-web"])
    error_message = "the web rule must require the web origin secret"
  }
  assert {
    condition     = nonsensitive(one(one(aws_lb_listener_rule.keycloak.condition).http_header).values) == toset(["origin-secret-keycloak"])
    error_message = "the Keycloak rule must require the Keycloak origin secret"
  }
  assert {
    condition     = aws_lb_listener_rule.web.priority == 10 && aws_lb_listener_rule.keycloak.priority == 20
    error_message = "rule priorities must stay 10 (web) and 20 (Keycloak)"
  }
}

run "health_checks_never_reach_the_database_check" {
  command = plan

  assert {
    condition     = aws_lb_target_group.web.health_check[0].path == "/" && aws_lb_target_group.keycloak.health_check[0].path == "/health/live" && aws_lb_target_group.keycloak.health_check[0].port == "9000"
    error_message = "web checks / and Keycloak /health/live on its management port (/health/ready validates the DB and would keep Neon awake)"
  }
  assert {
    condition     = output.health_check_paths == { web = "/", keycloak = "/health/live" }
    error_message = "the module must expose the health check path per target group"
  }
}

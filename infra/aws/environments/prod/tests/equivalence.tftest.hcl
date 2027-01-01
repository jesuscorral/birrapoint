# Plan equivalence fixture (FR-116, SC-035): every optional input is set so every conditional resource
# is planned, with release images, mocked providers and one plan run. `terraform test -verbose` prints
# the plan, which specs/109-infra-layout/scripts/compare-plans.mjs normalizes and compares across layouts.
mock_provider "aws" {
  mock_data "aws_availability_zones" {
    defaults = {
      names = ["eu-central-1a", "eu-central-1b", "eu-central-1c"]
    }
  }

  # A fixed id keeps the printed plan identical across runs (mocks otherwise generate a random one).
  mock_data "aws_ec2_managed_prefix_list" {
    defaults = {
      id = "pl-00000000"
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
  smtp_username      = "apikey"
  smtp_password      = "not-a-real-password"
  dockerhub_username = "hubuser"
  dockerhub_token    = "dckr_pat_fake"
  environment        = "PROD"
  release_version    = "1.2.3"
  neon_org_id        = "org-equivalence-1"
}

run "equivalence" {
  command = plan
}

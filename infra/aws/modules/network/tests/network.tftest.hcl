# Plan/apply-level tests of the network module (FR-113): VPC, subnets and the security groups that
# decide who reaches whom. The provider is mocked, so no credentials are needed:
#   terraform -chdir=infra/aws/modules/network init -backend=false && terraform -chdir=infra/aws/modules/network test
# Tests that compare one resource's attribute with another's id use `command = apply` (against the
# mocks): ids are unknown during a plain plan.

mock_provider "aws" {
  mock_data "aws_availability_zones" {
    defaults = {
      names = ["eu-central-1a", "eu-central-1b", "eu-central-1c"]
    }
  }
}

variables {
  name_prefix = "birrapoint-prod"
  vpc_name    = "birrapoint-prod-vpc"
  igw_name    = "birrapoint-prod-igw"
}

run "names_follow_the_convention" {
  command = plan

  assert {
    condition     = aws_vpc.main.tags["Name"] == "birrapoint-prod-vpc" && aws_internet_gateway.main.tags["Name"] == "birrapoint-prod-igw"
    error_message = "the VPC and the internet gateway must be named from their inputs"
  }
  assert {
    condition     = aws_security_group.alb.name == "birrapoint-prod-alb-sg" && aws_security_group.web.name == "birrapoint-prod-web-sg" && aws_security_group.api.name == "birrapoint-prod-api-sg" && aws_security_group.keycloak.name == "birrapoint-prod-kc-sg"
    error_message = "security groups must be birrapoint-prod-alb-sg/-web-sg/-api-sg/-kc-sg"
  }
  assert {
    condition     = [for s in aws_subnet.public : s.tags["Name"]] == ["birrapoint-prod-public-1", "birrapoint-prod-public-2"]
    error_message = "subnets must be birrapoint-prod-public-1/-2"
  }
}

run "alb_admits_only_the_cloudfront_prefix_list" {
  command = apply

  assert {
    condition     = aws_vpc_security_group_ingress_rule.alb_from_cloudfront.prefix_list_id == data.aws_ec2_managed_prefix_list.cloudfront.id
    error_message = "the ALB must admit only the CloudFront origin-facing prefix list"
  }
  assert {
    condition     = aws_vpc_security_group_ingress_rule.alb_from_cloudfront.from_port == 80 && aws_vpc_security_group_ingress_rule.alb_from_cloudfront.to_port == 80 && aws_vpc_security_group_ingress_rule.alb_from_cloudfront.ip_protocol == "tcp"
    error_message = "the ALB ingress must be tcp/80"
  }
  assert {
    condition     = aws_vpc_security_group_ingress_rule.alb_from_cloudfront.cidr_ipv4 == null
    error_message = "the ALB must not admit any CIDR"
  }
  assert {
    condition     = data.aws_ec2_managed_prefix_list.cloudfront.name == "com.amazonaws.global.cloudfront.origin-facing"
    error_message = "must look up the CloudFront origin-facing managed prefix list"
  }
}

run "api_admits_only_the_web_security_group" {
  command = apply

  assert {
    condition     = aws_vpc_security_group_ingress_rule.api_from_web.referenced_security_group_id == aws_security_group.web.id && aws_vpc_security_group_ingress_rule.api_from_web.from_port == 8080
    error_message = "the API must admit tcp/8080 only from the web security group"
  }
  assert {
    condition     = aws_vpc_security_group_ingress_rule.web_from_alb.referenced_security_group_id == aws_security_group.alb.id && aws_vpc_security_group_ingress_rule.keycloak_from_alb.referenced_security_group_id == aws_security_group.alb.id
    error_message = "web and Keycloak must admit only the ALB security group"
  }
  assert {
    condition     = aws_vpc_security_group_ingress_rule.keycloak_health_from_alb.referenced_security_group_id == aws_security_group.alb.id && aws_vpc_security_group_ingress_rule.keycloak_health_from_alb.from_port == 9000
    error_message = "Keycloak's management port 9000 (health checks) must admit only the ALB"
  }
}

run "alb_talks_only_to_its_targets" {
  command = apply

  assert {
    condition     = aws_vpc_security_group_egress_rule.alb_to_web.referenced_security_group_id == aws_security_group.web.id && aws_vpc_security_group_egress_rule.alb_to_keycloak.referenced_security_group_id == aws_security_group.keycloak.id && aws_vpc_security_group_egress_rule.alb_to_keycloak_health.referenced_security_group_id == aws_security_group.keycloak.id
    error_message = "the ALB egress must reach only the web and Keycloak security groups"
  }
  assert {
    condition     = aws_vpc_security_group_egress_rule.alb_to_keycloak_health.from_port == 9000 && aws_vpc_security_group_egress_rule.alb_to_web.from_port == 8080 && aws_vpc_security_group_egress_rule.alb_to_keycloak.from_port == 8080
    error_message = "the ALB egress ports must be 8080 (apps) and 9000 (Keycloak health checks)"
  }
}

run "tasks_reach_the_internet_without_a_nat_gateway" {
  command = plan

  assert {
    condition     = toset(keys(aws_vpc_security_group_egress_rule.tasks_all)) == toset(["web", "api", "keycloak"]) && alltrue([for r in aws_vpc_security_group_egress_rule.tasks_all : r.cidr_ipv4 == "0.0.0.0/0" && r.ip_protocol == "-1"])
    error_message = "web, API and Keycloak tasks need all outbound traffic (images, Neon, SMTP, AWS APIs) because there is no NAT gateway"
  }
}

run "two_public_subnets_in_two_zones" {
  command = plan

  assert {
    condition     = length(aws_subnet.public) == 2 && aws_subnet.public[0].availability_zone != aws_subnet.public[1].availability_zone
    error_message = "two public subnets in two availability zones"
  }
  assert {
    condition     = alltrue([for s in aws_subnet.public : s.map_public_ip_on_launch == false])
    error_message = "subnets must not hand out public IPs implicitly (tasks ask for one explicitly)"
  }
}

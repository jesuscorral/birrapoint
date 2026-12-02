# Plan-level tests of the CloudFront module (FR-113): the two distributions in front of the ALB, the
# origin secret and Forwarded headers they send, HSTS at the edge and the origin timeouts. The
# provider is mocked:
#   terraform -chdir=infra/aws/modules/cloudfront init -backend=false && terraform -chdir=infra/aws/modules/cloudfront test

mock_provider "aws" {}

variables {
  name_prefix          = "birrapoint-prod"
  web_comment          = "birrapoint-prod-web"
  keycloak_comment     = "birrapoint-prod-kc"
  alb_dns_name         = "birrapoint-prod-alb-123456789.eu-central-1.elb.amazonaws.com"
  origin_verify_header = "X-Origin-Verify"
  origin_verify_secrets = {
    web      = "origin-secret-web"
    keycloak = "origin-secret-keycloak"
  }
}

run "distributions_are_commented_from_their_inputs" {
  command = plan

  assert {
    condition     = aws_cloudfront_distribution.web.comment == "birrapoint-prod-web" && aws_cloudfront_distribution.keycloak.comment == "birrapoint-prod-kc"
    error_message = "distributions must be commented birrapoint-prod-web/-kc"
  }
}

run "cloudfront_sends_origin_secret_and_forwarded_proto" {
  command = plan

  assert {
    condition     = [for x in one(aws_cloudfront_distribution.keycloak.origin).custom_header : x.value if x.name == "Forwarded"] == ["proto=https"]
    error_message = "the Keycloak distribution must send Forwarded: proto=https (the ALB overwrites X-Forwarded-Proto with http)"
  }
  assert {
    condition     = [for x in one(aws_cloudfront_distribution.web.origin).custom_header : x.value if x.name == "Forwarded"] == ["proto=https"]
    error_message = "the web distribution must send Forwarded: proto=https"
  }
  assert {
    condition     = contains([for x in one(aws_cloudfront_distribution.web.origin).custom_header : x.name], "X-Origin-Verify") && contains([for x in one(aws_cloudfront_distribution.keycloak.origin).custom_header : x.name], "X-Origin-Verify")
    error_message = "both distributions must send the secret origin header"
  }
  assert {
    condition     = one(one(aws_cloudfront_distribution.web.origin).custom_origin_config).origin_protocol_policy == "http-only"
    error_message = "CloudFront reaches the ALB over HTTP (the ALB only admits CloudFront)"
  }
}

run "each_distribution_sends_its_own_origin_secret" {
  command = plan

  assert {
    condition     = nonsensitive([for x in one(aws_cloudfront_distribution.web.origin).custom_header : x.value if x.name == "X-Origin-Verify"]) == ["origin-secret-web"]
    error_message = "the web distribution must send the web origin secret"
  }
  assert {
    condition     = nonsensitive([for x in one(aws_cloudfront_distribution.keycloak.origin).custom_header : x.value if x.name == "X-Origin-Verify"]) == ["origin-secret-keycloak"]
    error_message = "the Keycloak distribution must send the Keycloak origin secret"
  }
  assert {
    condition     = one(aws_cloudfront_distribution.web.origin).domain_name == "birrapoint-prod-alb-123456789.eu-central-1.elb.amazonaws.com" && one(aws_cloudfront_distribution.keycloak.origin).domain_name == "birrapoint-prod-alb-123456789.eu-central-1.elb.amazonaws.com"
    error_message = "both distributions must use the ALB as their origin"
  }
}

run "cloudfront_adds_hsts" {
  command = apply

  assert {
    condition     = aws_cloudfront_response_headers_policy.security.name == "birrapoint-prod-security"
    error_message = "the response headers policy must be birrapoint-prod-security"
  }
  assert {
    condition     = one(aws_cloudfront_response_headers_policy.security.security_headers_config).strict_transport_security[0].access_control_max_age_sec >= 31536000 && one(aws_cloudfront_response_headers_policy.security.security_headers_config).strict_transport_security[0].override == true
    error_message = "HSTS max-age must be at least one year and override the origin"
  }
  assert {
    condition     = one(aws_cloudfront_response_headers_policy.security.security_headers_config).strict_transport_security[0].include_subdomains == false
    error_message = "HSTS must not include subdomains (cloudfront.net is shared)"
  }
  assert {
    condition     = aws_cloudfront_distribution.web.default_cache_behavior[0].response_headers_policy_id == aws_cloudfront_response_headers_policy.security.id && aws_cloudfront_distribution.keycloak.default_cache_behavior[0].response_headers_policy_id == aws_cloudfront_response_headers_policy.security.id
    error_message = "both distributions must attach the security headers policy"
  }
}

run "cloudfront_origin_timeouts" {
  command = plan

  assert {
    condition     = one(one(aws_cloudfront_distribution.web.origin).custom_origin_config).origin_read_timeout == 60 && one(one(aws_cloudfront_distribution.keycloak.origin).custom_origin_config).origin_read_timeout == 60
    error_message = "origin_read_timeout must be 60 s (the maximum without a quota increase)"
  }
  assert {
    condition     = one(one(aws_cloudfront_distribution.web.origin).custom_origin_config).origin_keepalive_timeout == 5 && one(one(aws_cloudfront_distribution.keycloak.origin).custom_origin_config).origin_keepalive_timeout == 5
    error_message = "origin_keepalive_timeout must be explicit (5 s)"
  }
}

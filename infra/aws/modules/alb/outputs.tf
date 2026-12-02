output "name" {
  description = "ALB name; read by the environment's wiring tests."
  value       = aws_lb.main.name
}

output "dns_name" {
  description = "DNS name of the ALB, the origin of both CloudFront distributions."
  value       = aws_lb.main.dns_name
}

output "origin_verify_header" {
  description = "Name of the header that carries the origin secret; the CloudFront distributions send it."
  value       = local.origin_verify_header
}

output "target_group_arns" {
  description = "Target group ARN per forwarded app (keys web and keycloak)."
  value = {
    web      = aws_lb_target_group.web.arn
    keycloak = aws_lb_target_group.keycloak.arn
  }
}

output "web_listener_rule_arn" {
  description = "ARN of the web forwarding rule; the web service lists it in wait_for so the rule exists before the service attaches to its target group."
  value       = aws_lb_listener_rule.web.arn
}

output "keycloak_listener_rule_arn" {
  description = "ARN of the Keycloak forwarding rule; the Keycloak service lists it in wait_for so the rule exists before the service attaches to its target group."
  value       = aws_lb_listener_rule.keycloak.arn
}

output "health_check_paths" {
  description = "Health check path per target group; read by the environment's wiring tests."
  value = {
    web      = aws_lb_target_group.web.health_check[0].path
    keycloak = aws_lb_target_group.keycloak.health_check[0].path
  }
}

output "origin_verify_values" {
  description = "Origin secret each listener rule requires, per app. Sensitive: exists so the environment root's tests can check each rule receives its own secret."
  value = {
    web      = one(one(aws_lb_listener_rule.web.condition).http_header).values
    keycloak = one(one(aws_lb_listener_rule.keycloak.condition).http_header).values
  }
  sensitive = true
}

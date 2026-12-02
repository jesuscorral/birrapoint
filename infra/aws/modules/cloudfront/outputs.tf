output "domain_names" {
  description = "Default *.cloudfront.net domain of each distribution (keys web and keycloak); the public URLs are https://<domain>."
  value = {
    web      = aws_cloudfront_distribution.web.domain_name
    keycloak = aws_cloudfront_distribution.keycloak.domain_name
  }
}

output "comments" {
  description = "Comment of each distribution; read by the environment's wiring tests."
  value = {
    web      = aws_cloudfront_distribution.web.comment
    keycloak = aws_cloudfront_distribution.keycloak.comment
  }
}

output "origin_verify_values" {
  description = "Origin secret each distribution sends, per app. Sensitive: exists so the environment root's tests can check each distribution receives its own secret."
  value = {
    web      = [for header in one(aws_cloudfront_distribution.web.origin).custom_header : header.value if header.name == var.origin_verify_header]
    keycloak = [for header in one(aws_cloudfront_distribution.keycloak.origin).custom_header : header.value if header.name == var.origin_verify_header]
  }
  sensitive = true
}

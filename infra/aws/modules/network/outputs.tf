output "vpc_id" {
  description = "Id of the VPC."
  value       = aws_vpc.main.id
}

output "vpc_name" {
  description = "Name tag of the VPC; read by the environment's wiring tests."
  value       = aws_vpc.main.tags["Name"]
}

output "public_subnet_ids" {
  description = "Ids of the public subnets, one per availability zone."
  value       = aws_subnet.public[*].id
}

output "security_group_ids" {
  description = "Security group id per tier: alb, web, api and keycloak."
  value = {
    alb      = aws_security_group.alb.id
    web      = aws_security_group.web.id
    api      = aws_security_group.api.id
    keycloak = aws_security_group.keycloak.id
  }
}

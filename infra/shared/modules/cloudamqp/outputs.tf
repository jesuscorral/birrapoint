output "instance_id" {
  description = "CloudAMQP instance id; the teardown deletes the instance by it."
  value       = cloudamqp_instance.main.id
}

output "instance_name" {
  description = "CloudAMQP instance name."
  value       = cloudamqp_instance.main.name
}

output "plan" {
  description = "Plan of the instance."
  value       = cloudamqp_instance.main.plan
}

output "region" {
  description = "Provider and region of the instance."
  value       = cloudamqp_instance.main.region
}

output "url" {
  description = "Address of the broker, with its user and password (ConnectionStrings:rabbitmq of the API)."
  value       = cloudamqp_instance.main.url
  sensitive   = true
}

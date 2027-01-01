# Message broker on CloudAMQP (FR-403, ADR-0059), shared by both clouds: one RabbitMQ instance per
# deployment. The application declares its queues and exchanges itself.

resource "cloudamqp_instance" "main" {
  name   = var.name
  plan   = var.plan
  region = var.region
  tags   = ["birrapoint"]
}

# Plan/apply-level tests of the shared CloudAMQP module (FR-403): the instance takes its settings from the
# environment root and hands it its address. The provider is mocked:
#   terraform -chdir=infra/shared/modules/cloudamqp init -backend=false && terraform -chdir=infra/shared/modules/cloudamqp test

mock_provider "cloudamqp" {
  mock_resource "cloudamqp_instance" {
    defaults = {
      id  = "1234"
      url = "amqps://user:mock-password@mock.rmq.cloudamqp.com/vhost"
    }
  }
}

variables {
  name   = "birrapoint-prod-amqp"
  plan   = "lemur"
  region = "amazon-web-services::eu-west-1"
}

run "instance_settings_come_from_the_inputs" {
  command = plan

  assert {
    condition     = cloudamqp_instance.main.name == "birrapoint-prod-amqp" && cloudamqp_instance.main.plan == "lemur" && cloudamqp_instance.main.region == "amazon-web-services::eu-west-1"
    error_message = "the instance must take its name, plan and region from the inputs"
  }
}

run "the_root_receives_the_id_and_the_address" {
  command = apply

  assert {
    condition     = output.instance_id == "1234" && output.instance_name == "birrapoint-prod-amqp"
    error_message = "the module must expose the id and name the teardown checks"
  }
  assert {
    condition     = nonsensitive(output.url) == "amqps://user:mock-password@mock.rmq.cloudamqp.com/vhost" && issensitive(output.url)
    error_message = "the address must be handed over unchanged and marked sensitive (FR-404)"
  }
}

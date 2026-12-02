variable "name" {
  description = "Service name and task definition family (birrapoint-<environment>-<acronym>, ADR-0021)."
  type        = string
}

variable "cluster_id" {
  description = "Id of the ECS cluster the service runs in."
  type        = string
}

variable "cpu" {
  description = "Fargate task CPU units (a valid combination with memory)."
  type        = number
}

variable "memory" {
  description = "Fargate task memory in MiB. The daprd sidecar (~100 MiB) shares it with the app."
  type        = number
}

variable "execution_role_arn" {
  description = "Task execution role: writes the log streams and reads the Docker Hub credentials."
  type        = string
}

variable "task_role_arn" {
  description = "Task role the app and its Dapr sidecar read secrets with; null for a service that reads none."
  type        = string
  default     = null
}

variable "container_name" {
  description = "Name of the app container."
  type        = string
}

variable "image" {
  description = "Full image reference, rendered by the caller (docker.io/<namespace>/birrapoint-<component>[-release]:<tag>)."
  type        = string
}

variable "container_ports" {
  description = "tcp ports the app container listens on."
  type        = list(number)
}

variable "environment" {
  description = "Environment variables of the app container; rendered as name/value pairs sorted by name."
  type        = map(string)
  default     = {}
}

variable "region" {
  description = "AWS region of the log group."
  type        = string
}

variable "log_group_name" {
  description = "CloudWatch log group of every container of the task."
  type        = string
}

variable "repository_credentials_secret_arn" {
  description = "Secrets Manager secret with the Docker Hub credentials every Docker Hub container pulls with."
  type        = string
}

variable "subnet_ids" {
  description = "Subnets the tasks run in."
  type        = list(string)
}

variable "security_group_ids" {
  description = "Security groups of the tasks."
  type        = list(string)
}

variable "desired_count" {
  description = "Number of tasks."
  type        = number
}

variable "deployment_minimum_healthy_percent" {
  description = "Minimum healthy percent during a deployment; null keeps the ECS default (100). 0 stops the old task before starting the new one."
  type        = number
  default     = null
}

variable "deployment_maximum_percent" {
  description = "Maximum percent during a deployment; null keeps the ECS default (200). 100 never runs two tasks at once."
  type        = number
  default     = null
}

variable "health_check_grace_period_seconds" {
  description = "Seconds the load balancer health check is ignored after a task starts; null for a service without a load balancer or with the default."
  type        = number
  default     = null
}

variable "dapr" {
  description = "Dapr init container and sidecar that read secrets with the task role; null means none. component_yaml is written by the init container into the shared volume the sidecar reads."
  type = object({
    app_id         = string
    component_yaml = string
    daprd_image    = string
    init_image     = string
    http_port      = number
    grpc_port      = number
  })
  default = null
}

variable "service_discovery" {
  description = "Cloud Map registry the service registers in; null means none."
  type = object({
    registry_arn = string
  })
  default = null
}

variable "load_balancer" {
  description = "Target group the service attaches to (the app container, on container_port); null means no load balancer."
  type = object({
    target_group_arn = string
    container_port   = number
  })
  default = null
}

variable "wait_for" {
  description = "Ids of resources of other modules that must exist before this service (ordering only: it changes no attribute)."
  type        = list(string)
  default     = []
}

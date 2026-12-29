variable "name" {
  description = "Prefix for the names of the containers, images, network and volume."
  type        = string
  default     = "shop-tf"
}

variable "web_port" {
  description = "Port of the UI on this machine."
  type        = number
  default     = 3000
}

variable "api_port" {
  description = "Port of the API on this machine."
  type        = number
  default     = 8080
}

variable "rabbitmq_ui_port" {
  description = "Port of the RabbitMQ management UI on this machine."
  type        = number
  default     = 15672
}

variable "mail_port" {
  description = "Port of the page that shows the caught emails on this machine."
  type        = number
  default     = 8025
}

variable "payment_port" {
  description = "Port of the test payment page on this machine."
  type        = number
  default     = 8090
}

variable "dashboard_port" {
  description = "Port of the monitoring dashboard on this machine."
  type        = number
  default     = 18888
}

variable "dashboard_token" {
  description = "Token for opening the monitoring dashboard, sending to it and reading its API, for local development only."
  type        = string
  sensitive   = true
  default     = "local-dashboard"
}

variable "payment_key" {
  description = "What the shop and the test payment provider know each other by, for local development only."
  type        = string
  sensitive   = true
  default     = "local-payments"
}

variable "sql_password" {
  description = "SQL Server password, for local development only. SQL Server reads it when the database volume is first created."
  type        = string
  sensitive   = true
  default     = "MyPass@word"

  validation {
    condition     = length(var.sql_password) >= 8 && !strcontains(var.sql_password, ";")
    error_message = "SQL Server needs at least 8 characters, and a semicolon would break the connection string."
  }
}

variable "admin_password" {
  description = "Password of the shop's admin, for local development only. The API reads it when it first creates the admin."
  type        = string
  sensitive   = true
  default     = "AdminPass@word"

  validation {
    condition     = length(var.admin_password) >= 8
    error_message = "The shop needs at least 8 characters."
  }
}

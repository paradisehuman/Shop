output "shop_url" {
  description = "The Shop UI."
  value       = "http://localhost:${docker_container.web.ports[0].external}"
}

output "swagger_url" {
  description = "Swagger UI for the REST endpoints."
  value       = "http://localhost:${docker_container.api.ports[0].external}/swagger"
}

output "graphql_url" {
  description = "The GraphQL endpoint and editor."
  value       = "http://localhost:${docker_container.api.ports[0].external}/graphql"
}

output "rabbitmq_url" {
  description = "RabbitMQ management UI (guest / guest)."
  value       = "http://localhost:${docker_container.rabbitmq.ports[0].external}"
}

output "mail_url" {
  description = "The emails that the shop sent."
  value       = "http://localhost:${docker_container.mail.ports[0].external}"
}

output "payments_url" {
  description = "The test payment provider. Its pages open from the checkout."
  value       = "http://localhost:${docker_container.payments.ports[0].external}"
}

output "dashboard_url" {
  description = "The monitoring dashboard. It asks for dashboard_token."
  value       = "http://localhost:${docker_container.dashboard.ports[0].external}"
}

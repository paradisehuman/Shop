# The same stack as compose.yaml.

locals {
  root = abspath("${path.module}/..")

  # Terraform rebuilds an image when one of these files changes.
  api_files = [for f in fileset(local.root, "Shop/**") : f if !can(regex("^Shop/(bin|obj)/", f))]
  web_files = [
    for f in setunion(fileset(local.root, "web/*"), fileset(local.root, "web/{src,public}/**")) : f
    if !startswith(f, "web/src/gql/")
  ]
  payment_files = [for f in fileset(local.root, "fake-payments/**") : f if !can(regex("^fake-payments/(bin|obj|data)/", f))]
}

resource "docker_network" "shop" {
  name = var.name
}

# "terraform destroy" deletes the volumes, and the database with them.
resource "docker_volume" "sqldata" {
  name = "${var.name}-sqldata"
}

# Keeps the payments, so that they can still be refunded after a restart.
resource "docker_volume" "payments" {
  name = "${var.name}-payments"
}

# Images

resource "docker_image" "sqlserver" {
  name         = "mcr.microsoft.com/mssql/server:2022-latest"
  platform     = "linux/amd64" # no arm64 build; Docker Desktop emulates it on Apple silicon
  keep_locally = true
}

resource "docker_image" "rabbitmq" {
  name         = "rabbitmq:3-management"
  keep_locally = true
}

resource "docker_image" "mail" {
  name         = "axllent/mailpit:v1.35"
  keep_locally = true
}

resource "docker_image" "dashboard" {
  name         = "mcr.microsoft.com/dotnet/aspire-dashboard:13.6"
  keep_locally = true
}

resource "docker_image" "api" {
  name = "${var.name}-api"

  build {
    context    = local.root
    dockerfile = "Shop/Dockerfile"
  }

  triggers = {
    files = sha1(join("", [for f in local.api_files : "${f}${filesha1("${local.root}/${f}")}"]))
  }
}

resource "docker_image" "web" {
  name = "${var.name}-web"

  build {
    context = "${local.root}/web"
  }

  triggers = {
    files = sha1(join("", [for f in local.web_files : "${f}${filesha1("${local.root}/${f}")}"]))
  }
}

resource "docker_image" "payments" {
  name = "${var.name}-payments"

  build {
    context = "${local.root}/fake-payments"
  }

  triggers = {
    files = sha1(join("", [for f in local.payment_files : "${f}${filesha1("${local.root}/${f}")}"]))
  }
}

# Containers. The network aliases are the host names that the containers use for each other.

resource "docker_container" "sqlserver" {
  name    = "${var.name}-sqlserver"
  image   = docker_image.sqlserver.image_id
  restart = "unless-stopped"

  env = [
    "ACCEPT_EULA=Y",
    "MSSQL_SA_PASSWORD=${var.sql_password}",
  ]

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["sqlserver"]
  }

  volumes {
    volume_name    = docker_volume.sqldata.name
    container_path = "/var/opt/mssql"
  }

  healthcheck {
    test         = ["CMD-SHELL", "/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U SA -P \"$MSSQL_SA_PASSWORD\" -Q 'SELECT 1' || exit 1"]
    interval     = "5s"
    timeout      = "5s"
    retries      = 30
    start_period = "10s"
  }

  # Terraform goes on to the API only when the database is healthy.
  wait         = true
  wait_timeout = 180
}

resource "docker_container" "rabbitmq" {
  name    = "${var.name}-rabbitmq"
  image   = docker_image.rabbitmq.image_id
  restart = "unless-stopped"

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["rabbitmq"]
  }

  ports {
    ip       = "127.0.0.1"
    internal = 15672
    external = var.rabbitmq_ui_port
  }

  healthcheck {
    test         = ["CMD", "rabbitmq-diagnostics", "-q", "check_port_connectivity"]
    interval     = "5s"
    timeout      = "10s"
    retries      = 20
    start_period = "10s"
  }

  wait         = true
  wait_timeout = 120
}

resource "docker_container" "api" {
  name    = "${var.name}-api"
  image   = docker_image.api.image_id
  restart = "unless-stopped"

  env = [
    "ConnectionStrings__DefaultConnection=Server=sqlserver,1433;Database=ShopDb;User Id=SA;Password=${var.sql_password};TrustServerCertificate=true",
    "RabbitMqOptions__Host=rabbitmq",
    "Database__MigrateOnStartup=true",
    "ASPNETCORE_FORWARDEDHEADERS_ENABLED=true", # see compose.yaml
    "Admin__Email=admin@example.com",
    "Admin__Password=${var.admin_password}",
    "Payment__Url=http://payments:8080",
    "Payment__Key=${var.payment_key}",
    "Payment__NotifyUrl=http://api:8080",
    "Email__Host=mail",                                   # the shop works without it
    "Email__ShopUrl=http://localhost:${var.web_port}",    # for the links in emails
    "OTEL_EXPORTER_OTLP_ENDPOINT=http://dashboard:18889", # the shop works without it
    "OTEL_EXPORTER_OTLP_HEADERS=x-otlp-api-key=${var.dashboard_token}",
    "OTEL_METRIC_EXPORT_INTERVAL=10000",
  ]

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["api"]
  }

  ports {
    ip       = "127.0.0.1"
    internal = 8080
    external = var.api_port
  }

  # Terraform goes on to the UI only when the API is healthy. The check is in its Dockerfile.
  wait         = true
  wait_timeout = 180

  # The API finds these by host name, so Terraform can't see the dependency itself.
  depends_on = [docker_container.sqlserver, docker_container.rabbitmq]

  # The API creates its queue when it starts, so a new, empty RabbitMQ needs a new API container.
  lifecycle {
    replace_triggered_by = [docker_container.rabbitmq.id]
  }
}

# Catches all emails and shows them, so nothing reaches real people. It keeps them in memory only.
resource "docker_container" "mail" {
  name    = "${var.name}-mail"
  image   = docker_image.mail.image_id
  restart = "unless-stopped"

  env = ["MP_DISABLE_VERSION_CHECK=true"] # it would ask GitHub

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["mail"]
  }

  ports {
    ip       = "127.0.0.1"
    internal = 8025
    external = var.mail_port
  }
}

# Stands in for a payment provider. No real money moves.
resource "docker_container" "payments" {
  name    = "${var.name}-payments"
  image   = docker_image.payments.image_id
  restart = "unless-stopped"

  env = [
    "Key=${var.payment_key}",
    "PublicUrl=http://localhost:${var.payment_port}", # where browsers open the payment page
  ]

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["payments"]
  }

  ports {
    ip       = "127.0.0.1"
    internal = 8080
    external = var.payment_port
  }

  volumes {
    volume_name    = docker_volume.payments.name
    container_path = "/data"
  }
}

# Shows what the API reports. It keeps that in memory only.
resource "docker_container" "dashboard" {
  name    = "${var.name}-dashboard"
  image   = docker_image.dashboard.image_id
  restart = "unless-stopped"

  env = [
    "DASHBOARD__FRONTEND__BROWSERTOKEN=${var.dashboard_token}",
    "DASHBOARD__OTLP__AUTHMODE=ApiKey",
    "DASHBOARD__OTLP__PRIMARYAPIKEY=${var.dashboard_token}",
    "DASHBOARD__API__PRIMARYAPIKEY=${var.dashboard_token}",
  ]

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["dashboard"]
  }

  ports {
    ip       = "127.0.0.1"
    internal = 18888
    external = var.dashboard_port
  }
}

resource "docker_container" "web" {
  name    = "${var.name}-web"
  image   = docker_image.web.image_id
  restart = "unless-stopped"

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["web"]
  }

  ports {
    ip       = "127.0.0.1"
    internal = 8080
    external = var.web_port
  }

  depends_on = [docker_container.api]
}

# Everything the pods need, in one secret that External Secrets copies into the
# cluster. Keys match `secretEnv` in deploy/helm/railbook/values.yaml.

resource "random_password" "app" {
  for_each = toset(["payment-webhook-secret", "admission-pass-secret"])
  length   = 48
  special  = false
}

locals {
  pg_host = aws_db_instance.postgres.address
  pg      = { for svc in ["identity", "catalog", "booking", "payment"] : svc => "Host=${local.pg_host};Database=railbook;Username=${svc}_svc;Password=${random_password.db[svc].result};SSL Mode=Require" }
  amqp    = replace(aws_mq_broker.rabbitmq.instances[0].endpoints[0], "amqps://", "amqps://railbook:${random_password.mq.result}@")

  app_secret = {
    "identity-db"            = local.pg.identity
    "catalog-db"             = local.pg.catalog
    "booking-db"             = "${local.pg.booking};Maximum Pool Size=50"
    "booking-worker-db"      = "${local.pg.booking};Maximum Pool Size=10"
    "payment-db"             = local.pg.payment
    "rabbitmq"               = local.amqp
    "valkey"                 = "${aws_elasticache_replication_group.valkey.primary_endpoint_address}:6379,ssl=true,password=${random_password.valkey.result},abortConnect=false"
    "payment-webhook-secret" = random_password.app["payment-webhook-secret"].result
    "admission-pass-secret"  = random_password.app["admission-pass-secret"].result
    # For the db-init hook Job, which creates the per-service roles.
    "postgres-admin"       = "host=${local.pg_host} dbname=railbook user=railbook password=${random_password.db["admin"].result} sslmode=require"
    "identity-db-password" = random_password.db["identity"].result
    "catalog-db-password"  = random_password.db["catalog"].result
    "booking-db-password"  = random_password.db["booking"].result
    "payment-db-password"  = random_password.db["payment"].result
    "smtp-username"        = var.email_domain == "" ? "" : aws_iam_access_key.smtp[0].id
    "smtp-password"        = var.email_domain == "" ? "" : aws_iam_access_key.smtp[0].ses_smtp_password_v4
    # Optional: empty values mean mock payments / no bootstrapped admin.
    "razorpay-key-id"         = var.razorpay_key_id
    "razorpay-key-secret"     = var.razorpay_key_secret
    "razorpay-webhook-secret" = var.razorpay_webhook_secret
    "admin-email"             = var.admin_email
    "admin-password"          = var.admin_password
  }
}

resource "aws_secretsmanager_secret" "app" {
  name                    = "railbook/${var.environment}/app"
  recovery_window_in_days = var.environment == "prod" ? 30 : 0
}

resource "aws_secretsmanager_secret_version" "app" {
  secret_id     = aws_secretsmanager_secret.app.id
  secret_string = jsonencode(local.app_secret)
}

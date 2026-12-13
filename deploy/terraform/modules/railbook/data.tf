# Managed state stores, reachable only from the cluster's nodes and pods.

resource "aws_security_group" "data" {
  name        = "${local.name}-data"
  description = "Postgres, Valkey and RabbitMQ: from EKS nodes only"
  vpc_id      = module.vpc.vpc_id
}

resource "aws_vpc_security_group_ingress_rule" "data" {
  for_each = {
    postgres = 5432
    valkey   = 6379
    amqps    = 5671
  }
  security_group_id            = aws_security_group.data.id
  referenced_security_group_id = module.eks.node_security_group_id
  from_port                    = each.value
  to_port                      = each.value
  ip_protocol                  = "tcp"
  description                  = each.key
}

# ---- PostgreSQL (one database, one schema + role per service) ----------------

resource "random_password" "db" {
  for_each = toset(["admin", "identity", "catalog", "booking", "payment"])
  length   = 32
  special  = false
}

resource "aws_db_parameter_group" "postgres" {
  name   = "${local.name}-pg17"
  family = "postgres17"
  parameter {
    name  = "log_min_duration_statement"
    value = "250"
  }
  parameter {
    name  = "rds.force_ssl"
    value = "1"
  }
}

resource "aws_db_instance" "postgres" {
  identifier     = local.name
  engine         = "postgres"
  engine_version = "17"
  instance_class = var.db_instance_class
  multi_az       = var.db_multi_az

  allocated_storage     = var.db_allocated_storage
  max_allocated_storage = var.db_allocated_storage * 4
  storage_type          = "gp3"
  storage_encrypted     = true

  db_name  = "railbook"
  username = "railbook"
  password = random_password.db["admin"].result

  db_subnet_group_name   = module.vpc.database_subnet_group_name
  vpc_security_group_ids = [aws_security_group.data.id]
  parameter_group_name   = aws_db_parameter_group.postgres.name

  backup_retention_period         = 7
  deletion_protection             = var.db_deletion_protection
  skip_final_snapshot             = !var.db_deletion_protection
  final_snapshot_identifier       = var.db_deletion_protection ? "${local.name}-final" : null
  performance_insights_enabled    = true
  enabled_cloudwatch_logs_exports = ["postgresql"]
  auto_minor_version_upgrade      = true
  copy_tags_to_snapshot           = true
}

# ---- Valkey (waiting room, notification de-duplication) ---------------------

resource "random_password" "valkey" {
  length  = 32
  special = false
}

resource "aws_elasticache_subnet_group" "valkey" {
  name       = local.name
  subnet_ids = module.vpc.database_subnets
}

resource "aws_elasticache_replication_group" "valkey" {
  replication_group_id = local.name
  description          = "RailBook ${var.environment}"
  engine               = "valkey"
  engine_version       = "8.0"
  node_type            = var.cache_node_type
  num_cache_clusters   = 1 + var.cache_replicas
  port                 = 6379

  automatic_failover_enabled = var.cache_replicas > 0
  multi_az_enabled           = var.cache_replicas > 0

  subnet_group_name  = aws_elasticache_subnet_group.valkey.name
  security_group_ids = [aws_security_group.data.id]

  at_rest_encryption_enabled = true
  transit_encryption_enabled = true
  auth_token                 = random_password.valkey.result
  snapshot_retention_limit   = 1
}

# ---- RabbitMQ (Amazon MQ) ---------------------------------------------------------

resource "random_password" "mq" {
  length  = 32
  special = false
}

resource "aws_mq_broker" "rabbitmq" {
  broker_name                = local.name
  engine_type                = "RabbitMQ"
  engine_version             = "3.13"
  host_instance_type         = var.mq_instance_type
  deployment_mode            = var.mq_cluster ? "CLUSTER_MULTI_AZ" : "SINGLE_INSTANCE"
  subnet_ids                 = var.mq_cluster ? slice(module.vpc.database_subnets, 0, 3) : [module.vpc.database_subnets[0]]
  security_groups            = [aws_security_group.data.id]
  publicly_accessible        = false
  auto_minor_version_upgrade = true

  user {
    username = "railbook"
    password = random_password.mq.result
  }

  logs {
    general = true
  }
}

# ---- Email (SES SMTP) -------------------------------------------------------------

resource "aws_sesv2_email_identity" "domain" {
  count          = var.email_domain == "" ? 0 : 1
  email_identity = var.email_domain
}

resource "aws_iam_user" "smtp" {
  count = var.email_domain == "" ? 0 : 1
  name  = "${local.name}-smtp"
}

resource "aws_iam_user_policy" "smtp" {
  count = var.email_domain == "" ? 0 : 1
  user  = aws_iam_user.smtp[0].name
  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect    = "Allow"
      Action    = "ses:SendRawEmail"
      Resource  = aws_sesv2_email_identity.domain[0].arn
      Condition = { StringLike = { "ses:FromAddress" = "*@${var.email_domain}" } }
    }]
  })
}

# SMTP needs a long-lived key; it can only send mail from this domain.
resource "aws_iam_access_key" "smtp" {
  count = var.email_domain == "" ? 0 : 1
  user  = aws_iam_user.smtp[0].name
}

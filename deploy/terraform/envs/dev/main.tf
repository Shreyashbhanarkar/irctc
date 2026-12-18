# dev: the cheapest shape that still runs the real topology (~$150/month while up).
# Torn down nightly by .github/workflows/teardown.yml when DEV_NIGHTLY_TEARDOWN=true.
module "railbook" {
  source = "../../modules/railbook"
  providers = {
    aws           = aws
    aws.us_east_1 = aws.us_east_1
  }

  environment           = "dev"
  region                = var.region
  github_repository     = var.github_repository
  github_repository_ids = var.github_repository_ids
  email_domain          = var.email_domain

  razorpay_key_id         = var.razorpay_key_id
  razorpay_key_secret     = var.razorpay_key_secret
  razorpay_webhook_secret = var.razorpay_webhook_secret
  admin_email             = var.admin_email
  admin_password          = var.admin_password

  vpc_cidr           = "10.40.0.0/16"
  az_count           = 2
  single_nat_gateway = true

  node_instance_types = ["t3.large", "t3a.large"]
  node_capacity_type  = "SPOT"
  node_min            = 2
  node_desired        = 2
  node_max            = 5

  db_instance_class      = "db.t4g.micro"
  db_multi_az            = false
  db_allocated_storage   = 20
  db_deletion_protection = false

  cache_node_type = "cache.t4g.micro"
  cache_replicas  = 0
  # RabbitMQ's smallest Amazon MQ size (mq.t3.micro is ActiveMQ-only).
  mq_instance_type = "mq.m7g.medium"
  mq_cluster       = false

  # CloudFront needs the account verified by AWS Support first; flip to true after.
  cdn_enabled = false
}

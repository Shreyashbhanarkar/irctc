# prod: three AZs, Multi-AZ database, replicated cache, clustered broker.
module "railbook" {
  source = "../../modules/railbook"
  providers = {
    aws           = aws
    aws.us_east_1 = aws.us_east_1
  }

  environment           = "prod"
  region                = var.region
  github_repository     = var.github_repository
  github_repository_ids = var.github_repository_ids
  email_domain          = var.email_domain

  razorpay_key_id         = var.razorpay_key_id
  razorpay_key_secret     = var.razorpay_key_secret
  razorpay_webhook_secret = var.razorpay_webhook_secret
  admin_email             = var.admin_email
  admin_password          = var.admin_password

  vpc_cidr           = "10.50.0.0/16"
  az_count           = 3
  single_nat_gateway = false

  node_instance_types = ["m6i.large", "m6a.large"]
  node_min            = 3
  node_desired        = 3
  node_max            = 15

  db_instance_class      = "db.r6g.large"
  db_multi_az            = true
  db_allocated_storage   = 100
  db_deletion_protection = true

  cache_node_type  = "cache.r7g.large"
  cache_replicas   = 1
  mq_instance_type = "mq.m7g.medium"
  mq_cluster       = true
}

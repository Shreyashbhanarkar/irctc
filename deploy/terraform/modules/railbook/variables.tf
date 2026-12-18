variable "environment" {
  description = "dev or prod. Names every resource."
  type        = string
}

variable "region" {
  type = string
}

variable "github_repository" {
  description = "owner/name; the deploy and web roles trust this repository's GitHub environment."
  type        = string
}

variable "vpc_cidr" {
  type    = string
  default = "10.40.0.0/16"
}

variable "az_count" {
  description = "Availability zones. 3 for prod; 2 is the minimum EKS and RDS accept."
  type        = number
  default     = 3
}

variable "single_nat_gateway" {
  description = "One NAT for the VPC (cheaper, one AZ of egress) instead of one per AZ."
  type        = bool
  default     = false
}

variable "kubernetes_version" {
  type    = string
  default = "1.33"
}

variable "node_instance_types" {
  description = "x86 instance types (images are linux/amd64)."
  type        = list(string)
  default     = ["t3.large"]
}

variable "node_capacity_type" {
  description = "ON_DEMAND or SPOT for the general node group."
  type        = string
  default     = "ON_DEMAND"
}

variable "node_min" {
  type    = number
  default = 3
}

variable "node_max" {
  type    = number
  default = 10
}

variable "node_desired" {
  type    = number
  default = 3
}

variable "db_instance_class" {
  type    = string
  default = "db.t4g.medium"
}

variable "db_multi_az" {
  type    = bool
  default = true
}

variable "db_allocated_storage" {
  type    = number
  default = 50
}

variable "db_deletion_protection" {
  type    = bool
  default = true
}

variable "cache_node_type" {
  type    = string
  default = "cache.t4g.small"
}

variable "cache_replicas" {
  description = "Read replicas per shard (0 = single node)."
  type        = number
  default     = 1
}

variable "mq_instance_type" {
  type    = string
  default = "mq.m7g.medium"
}

variable "mq_cluster" {
  description = "Three-node RabbitMQ cluster instead of a single broker."
  type        = bool
  default     = true
}

variable "email_domain" {
  description = "SES-verified domain for ticket emails (DNS records are output). Empty: emails go nowhere."
  type        = string
  default     = ""
}

variable "waf_rate_limit" {
  description = "Requests per 5 minutes from one IP before CloudFront's WAF blocks it."
  type        = number
  default     = 2000
}

variable "github_repository_ids" {
  description = "owner_id/repo_id of the repository. GitHub's OIDC subject can carry these IDs (repo:owner@id/name@id:...); empty trusts only the name form."
  type        = string
  default     = ""
}

variable "cdn_enabled" {
  description = "CloudFront + WAF in front. false serves the web pods straight from a public ALB (for accounts CloudFront has not verified yet)."
  type        = bool
  default     = true
}

variable "razorpay_key_id" {
  description = "Razorpay key id (rzp_test_... or rzp_live_...). Empty uses the built-in mock provider."
  type        = string
  default     = ""
}

variable "razorpay_key_secret" {
  type      = string
  default   = ""
  sensitive = true
}

variable "razorpay_webhook_secret" {
  type      = string
  default   = ""
  sensitive = true
}

variable "admin_email" {
  description = "Account made admin at start-up (created with admin_password if missing). Empty skips it."
  type        = string
  default     = ""
}

variable "admin_password" {
  type      = string
  default   = ""
  sensitive = true
}

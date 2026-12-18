variable "region" {
  type    = string
  default = "ap-south-1"
}

variable "github_repository" {
  description = "owner/name. CI sets TF_VAR_github_repository."
  type        = string
}

variable "email_domain" {
  type    = string
  default = ""
}

variable "github_repository_ids" {
  description = "owner_id/repo_id of the repository. GitHub's OIDC subject can carry these IDs (repo:owner@id/name@id:...); empty trusts only the name form."
  type        = string
  default     = ""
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

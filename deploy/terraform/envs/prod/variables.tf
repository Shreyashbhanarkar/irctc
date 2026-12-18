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

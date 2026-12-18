variable "region" {
  type    = string
  default = "ap-southeast-2"
}

variable "github_repository" {
  description = "owner/name. CI sets TF_VAR_github_repository."
  type        = string
}

variable "email_domain" {
  type    = string
  default = ""
}

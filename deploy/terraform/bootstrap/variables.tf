variable "region" {
  description = "AWS region for state, registry and the environments."
  type        = string
  default     = "ap-southeast-2"
}

variable "github_repository" {
  description = "owner/name of the GitHub repository allowed to assume the CI roles."
  type        = string
}

variable "services" {
  description = "Image repositories to create (one per deployable)."
  type        = list(string)
  default     = ["gateway", "identity", "catalog", "booking", "booking-worker", "payment", "waitingroom", "notification", "web"]
}

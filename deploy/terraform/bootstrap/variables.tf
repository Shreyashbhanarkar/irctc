variable "region" {
  description = "AWS region for state, registry and the environments."
  type        = string
  default     = "ap-south-1"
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

variable "github_repository_ids" {
  description = "owner_id/repo_id of the repository. GitHub's OIDC subject can carry these IDs (repo:owner@id/name@id:...); empty trusts only the name form."
  type        = string
  default     = ""
}

variable "github_repository_former_names" {
  description = "Earlier names of the repository (same owner) that the CI roles keep trusting, e.g. [\"irctc\"] after a rename. Drop them once nothing runs under the old name."
  type        = list(string)
  default     = []
}

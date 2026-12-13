terraform {
  required_version = ">= 1.10"
  required_providers {
    aws = {
      source  = "hashicorp/aws"
      version = "~> 6.0"
    }
  }
  # Local state on purpose: this creates the remote state bucket everything else uses.
}

provider "aws" {
  region = var.region
  default_tags {
    tags = { Project = "railbook", ManagedBy = "terraform", Stack = "bootstrap" }
  }
}

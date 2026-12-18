# Bucket and table come from deploy/terraform/bootstrap (account id in the bucket name):
#   terraform init -backend-config="bucket=railbook-tfstate-<account-id>"
terraform {
  required_version = ">= 1.10"
  required_providers {
    aws = {
      source  = "hashicorp/aws"
      version = "~> 6.0"
    }
    helm = {
      source  = "hashicorp/helm"
      version = "~> 3.0"
    }
  }

  backend "s3" {
    key            = "railbook/prod.tfstate"
    region         = "ap-south-1"
    dynamodb_table = "railbook-tflock"
    encrypt        = true
  }
}

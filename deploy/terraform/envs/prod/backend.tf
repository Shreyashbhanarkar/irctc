# Bucket and table come from deploy/terraform/bootstrap (account id in the bucket name):
#   terraform init -backend-config="bucket=railbook-tfstate-<account-id>"
terraform {
  backend "s3" {
    key            = "railbook/prod.tfstate"
    region         = "ap-south-1"
    dynamodb_table = "railbook-tflock"
    encrypt        = true
  }
}

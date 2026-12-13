provider "aws" {
  region = var.region
  default_tags {
    tags = { Project = "railbook", Environment = "prod", ManagedBy = "terraform" }
  }
}

# CloudFront's WAF must live in us-east-1.
provider "aws" {
  alias  = "us_east_1"
  region = "us-east-1"
  default_tags {
    tags = { Project = "railbook", Environment = "prod", ManagedBy = "terraform" }
  }
}

provider "helm" {
  kubernetes = {
    host                   = module.railbook.cluster_endpoint
    cluster_ca_certificate = base64decode(module.railbook.cluster_ca)
    exec = {
      api_version = "client.authentication.k8s.io/v1beta1"
      command     = "aws"
      args        = ["eks", "get-token", "--cluster-name", module.railbook.cluster_name, "--region", var.region]
    }
  }
}

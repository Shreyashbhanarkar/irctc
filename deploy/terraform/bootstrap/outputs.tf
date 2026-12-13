output "state_bucket" {
  value = aws_s3_bucket.state.bucket
}

output "lock_table" {
  value = aws_dynamodb_table.lock.name
}

output "ecr_registry" {
  value = "${local.account_id}.dkr.ecr.${var.region}.amazonaws.com"
}

output "oidc_provider_arn" {
  value = aws_iam_openid_connect_provider.github.arn
}

# Repository variables for GitHub Actions.
output "github_variables" {
  value = {
    AWS_REGION            = var.region
    TF_STATE_BUCKET       = aws_s3_bucket.state.bucket
    AWS_ROLE_BUILD        = aws_iam_role.github["build"].arn
    AWS_ROLE_TERRAFORM    = aws_iam_role.github["terraform"].arn
    AWS_ROLE_TF_PLAN_DEV  = aws_iam_role.github["tf_plan_dev"].arn
    AWS_ROLE_TF_PLAN_PROD = aws_iam_role.github["tf_plan_prod"].arn
  }
}

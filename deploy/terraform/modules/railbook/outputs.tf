output "cluster_name" {
  value = module.eks.cluster_name
}

locals {
  app_url = var.cdn_enabled ? "https://${aws_cloudfront_distribution.app[0].domain_name}" : "http://${aws_lb.gateway.dns_name}"
}

output "app_url" {
  value = local.app_url
}

# Variables for this GitHub environment (Settings > Environments > dev|prod).
output "github_environment_variables" {
  value = {
    APP_URL                    = local.app_url
    AWS_ROLE_DEPLOY            = aws_iam_role.deploy.arn
    AWS_ROLE_WEB               = aws_iam_role.web.arn
    EKS_CLUSTER                = module.eks.cluster_name
    WEB_BUCKET                 = aws_s3_bucket.web.bucket
    CLOUDFRONT_DISTRIBUTION_ID = var.cdn_enabled ? aws_cloudfront_distribution.app[0].id : ""
    ALB_TARGET_GROUP_ARN       = aws_lb_target_group.gateway.arn
    APP_SECRET_NAME            = aws_secretsmanager_secret.app.name
  }
}

output "ses_dns_records" {
  description = "DKIM CNAMEs to publish for the email domain."
  value = var.email_domain == "" ? [] : [
    for token in aws_sesv2_email_identity.domain[0].dkim_signing_attributes[0].tokens :
    { name = "${token}._domainkey.${var.email_domain}", type = "CNAME", value = "${token}.dkim.amazonses.com" }
  ]
}

output "cluster_endpoint" {
  value = module.eks.cluster_endpoint
}

output "cluster_ca" {
  value = module.eks.cluster_certificate_authority_data
}

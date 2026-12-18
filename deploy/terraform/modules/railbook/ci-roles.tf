# Roles GitHub Actions assumes for this environment (jobs bound to the
# GitHub environment of the same name, so prod needs its approval).

# Created by the bootstrap stack.
data "aws_iam_openid_connect_provider" "github" {
  url = "https://token.actions.githubusercontent.com"
}

data "aws_iam_policy_document" "github_env" {
  statement {
    actions = ["sts:AssumeRoleWithWebIdentity"]
    principals {
      type        = "Federated"
      identifiers = [data.aws_iam_openid_connect_provider.github.arn]
    }
    condition {
      test     = "StringEquals"
      variable = "token.actions.githubusercontent.com:aud"
      values   = ["sts.amazonaws.com"]
    }
    condition {
      test     = "StringEquals"
      variable = "token.actions.githubusercontent.com:sub"
      values = concat(["repo:${var.github_repository}:environment:${var.environment}"],
        var.github_repository_ids == "" ? [] : [format("repo:%s@%s/%s@%s:environment:%s",
          split("/", var.github_repository)[0], split("/", var.github_repository_ids)[0],
      split("/", var.github_repository)[1], split("/", var.github_repository_ids)[1], var.environment)])
    }
  }
}

# Deploy: Helm into the cluster (EKS access entry in eks.tf) and promote image tags.
resource "aws_iam_role" "deploy" {
  name               = "${local.name}-gha-deploy"
  assume_role_policy = data.aws_iam_policy_document.github_env.json
}

resource "aws_iam_role_policy" "deploy" {
  role = aws_iam_role.deploy.id
  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [
      { Effect = "Allow", Action = ["eks:DescribeCluster"], Resource = module.eks.cluster_arn },
      { Effect = "Allow", Action = ["ecr:GetAuthorizationToken"], Resource = "*" },
      {
        Effect   = "Allow"
        Action   = ["ecr:BatchGetImage", "ecr:DescribeImages", "ecr:GetDownloadUrlForLayer", "ecr:PutImage"]
        Resource = "arn:aws:ecr:${var.region}:${data.aws_caller_identity.current.account_id}:repository/railbook/*"
      },
    ]
  })
}

# Web: upload the SPA and invalidate CloudFront.
resource "aws_iam_role" "web" {
  name               = "${local.name}-gha-web"
  assume_role_policy = data.aws_iam_policy_document.github_env.json
}

resource "aws_iam_role_policy" "web" {
  role = aws_iam_role.web.id
  policy = jsonencode({
    Version = "2012-10-17"
    Statement = concat([
      { Effect = "Allow", Action = ["s3:ListBucket"], Resource = aws_s3_bucket.web.arn },
      { Effect = "Allow", Action = ["s3:GetObject", "s3:PutObject", "s3:DeleteObject"], Resource = "${aws_s3_bucket.web.arn}/*" },
      ], var.cdn_enabled ? [
      { Effect = "Allow", Action = ["cloudfront:CreateInvalidation", "cloudfront:GetInvalidation"], Resource = aws_cloudfront_distribution.app[0].arn },
    ] : [])
  })
}

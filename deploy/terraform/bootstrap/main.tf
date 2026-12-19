# One-time, per AWS account: Terraform state, the image registry, and the
# GitHub OIDC trust plus the account-wide CI roles. Run locally by an admin:
#   terraform init && terraform apply -var github_repository=owner/repo
# Environment stacks (envs/dev, envs/prod) create everything else.

data "aws_caller_identity" "current" {}

locals {
  account_id = data.aws_caller_identity.current.account_id
  owner      = split("/", var.github_repository)[0]

  # The current name plus any former names, so a rename does not lock CI out.
  names = distinct(concat([split("/", var.github_repository)[1]], var.github_repository_former_names))

  # GitHub may send the ID-based subject (repo:owner@id/name@id:...); trust both forms.
  repo_names = [for n in local.names : "repo:${local.owner}/${n}"]
  repo_ids   = var.github_repository_ids == "" ? [] : [for n in local.names : format("repo:%s@%s/%s@%s",
  local.owner, split("/", var.github_repository_ids)[0], n, split("/", var.github_repository_ids)[1])]
  repos      = concat(local.repo_names, local.repo_ids)
}

# ---- Terraform state ---------------------------------------------------------

resource "aws_s3_bucket" "state" {
  bucket = "railbook-tfstate-${local.account_id}"
}

resource "aws_s3_bucket_versioning" "state" {
  bucket = aws_s3_bucket.state.id
  versioning_configuration { status = "Enabled" }
}

resource "aws_s3_bucket_server_side_encryption_configuration" "state" {
  bucket = aws_s3_bucket.state.id
  rule {
    apply_server_side_encryption_by_default { sse_algorithm = "aws:kms" }
    bucket_key_enabled = true
  }
}

resource "aws_s3_bucket_public_access_block" "state" {
  bucket                  = aws_s3_bucket.state.id
  block_public_acls       = true
  block_public_policy     = true
  ignore_public_acls      = true
  restrict_public_buckets = true
}

resource "aws_dynamodb_table" "lock" {
  name         = "railbook-tflock"
  billing_mode = "PAY_PER_REQUEST"
  hash_key     = "LockID"
  attribute {
    name = "LockID"
    type = "S"
  }
  point_in_time_recovery { enabled = true }
  server_side_encryption { enabled = true }
}

# ---- Image registry ------------------------------------------------------------

resource "aws_ecr_repository" "service" {
  for_each             = toset(var.services)
  name                 = "railbook/${each.key}"
  image_tag_mutability = "IMMUTABLE"
  image_scanning_configuration { scan_on_push = true }
  encryption_configuration { encryption_type = "KMS" }
}

resource "aws_ecr_lifecycle_policy" "service" {
  for_each   = aws_ecr_repository.service
  repository = each.value.name
  policy = jsonencode({
    rules = [{
      rulePriority = 1
      description  = "Keep the last 50 images"
      selection    = { tagStatus = "any", countType = "imageCountMoreThan", countNumber = 50 }
      action       = { type = "expire" }
    }]
  })
}

# ---- GitHub Actions OIDC ---------------------------------------------------------

resource "aws_iam_openid_connect_provider" "github" {
  url            = "https://token.actions.githubusercontent.com"
  client_id_list = ["sts.amazonaws.com"]
}

data "aws_iam_policy_document" "github_trust" {
  for_each = {
    # build-images on main, and on PRs for the scan-only path
    build = flatten([for r in local.repos : ["${r}:ref:refs/heads/main", "${r}:pull_request"]])
    # terraform plan on PRs (read-only) per environment
    tf_plan_dev  = [for r in local.repos : "${r}:pull_request"]
    tf_plan_prod = [for r in local.repos : "${r}:pull_request"]
    # terraform apply / teardown: main branch jobs bound to an environment
    terraform = flatten([for r in local.repos : ["${r}:environment:dev", "${r}:environment:prod", "${r}:ref:refs/heads/main"]])
  }
  statement {
    actions = ["sts:AssumeRoleWithWebIdentity"]
    principals {
      type        = "Federated"
      identifiers = [aws_iam_openid_connect_provider.github.arn]
    }
    condition {
      test     = "StringEquals"
      variable = "token.actions.githubusercontent.com:aud"
      values   = ["sts.amazonaws.com"]
    }
    condition {
      test     = "StringLike"
      variable = "token.actions.githubusercontent.com:sub"
      values   = each.value
    }
  }
}

resource "aws_iam_role" "github" {
  for_each             = data.aws_iam_policy_document.github_trust
  name                 = "railbook-gha-${replace(each.key, "_", "-")}"
  assume_role_policy   = each.value.json
  max_session_duration = 3600
}

# Build: push and sign images in our repositories only.
data "aws_iam_policy_document" "build" {
  statement {
    actions   = ["ecr:GetAuthorizationToken"]
    resources = ["*"]
  }
  statement {
    actions = [
      "ecr:BatchCheckLayerAvailability", "ecr:BatchGetImage", "ecr:CompleteLayerUpload", "ecr:DescribeImages",
      "ecr:GetDownloadUrlForLayer", "ecr:InitiateLayerUpload", "ecr:PutImage", "ecr:UploadLayerPart",
    ]
    resources = [for r in aws_ecr_repository.service : r.arn]
  }
}

resource "aws_iam_role_policy" "build" {
  role   = aws_iam_role.github["build"].id
  policy = data.aws_iam_policy_document.build.json
}

# Plan: read everything, plus the state lock.
resource "aws_iam_role_policy_attachment" "plan_read" {
  for_each   = toset(["tf_plan_dev", "tf_plan_prod"])
  role       = aws_iam_role.github[each.key].name
  policy_arn = "arn:aws:iam::aws:policy/ReadOnlyAccess"
}

data "aws_iam_policy_document" "state" {
  statement {
    actions   = ["s3:GetObject", "s3:PutObject", "s3:DeleteObject", "s3:ListBucket"]
    resources = [aws_s3_bucket.state.arn, "${aws_s3_bucket.state.arn}/*"]
  }
  statement {
    actions   = ["dynamodb:GetItem", "dynamodb:PutItem", "dynamodb:DeleteItem", "dynamodb:DescribeTable"]
    resources = [aws_dynamodb_table.lock.arn]
  }
}

resource "aws_iam_role_policy" "plan_state" {
  for_each = toset(["tf_plan_dev", "tf_plan_prod"])
  role     = aws_iam_role.github[each.key].id
  policy   = data.aws_iam_policy_document.state.json
}

# Apply creates VPCs, clusters, databases and IAM roles, so it needs broad
# rights. It is limited to main-branch jobs in approved GitHub environments.
resource "aws_iam_role_policy_attachment" "terraform_admin" {
  role       = aws_iam_role.github["terraform"].name
  policy_arn = "arn:aws:iam::aws:policy/AdministratorAccess"
}

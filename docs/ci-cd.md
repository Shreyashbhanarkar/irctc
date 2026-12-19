# CI/CD

All pipelines are GitHub Actions in `.github/workflows/`. Every third-party action is pinned to a commit SHA (Dependabot keeps them current).

Workflows **skip themselves** until the code they act on exists (no `RailBook.slnx` → no .NET job, no chart → no deploy, no AWS vars → no image push). `main` stays green while the project is built phase by phase.

## Workflows

| File | Trigger | Purpose |
|---|---|---|
| `ci.yml` | PR, push to main | .NET build (`-warnaserror`) + tests (Testcontainers) + coverage; web lint/typecheck/test/build. Path-filtered. **`CI OK` is the single required check.** |
| `quality.yml` | PR, push to main | actionlint, `dotnet format`, Hadolint, Helm lint + kubeconform, Terraform fmt/validate/tflint |
| `security.yml` | PR, push, nightly | CodeQL, Gitleaks, NuGet + npm vulnerability audit, Trivy fs + IaC scan |
| `build-images.yml` | push to main (src changes) | Builds changed services, re-tags unchanged ones, so every service has `sha-<7>`. Pushes to ECR, Trivy-scans, cosign-signs, attaches SBOM + provenance |
| `deploy.yml` | after Build images (dev), tag `v*.*.*` (prod), manual | Verifies signatures → promotes `sha-x` → `vX.Y.Z` (prod) → `helm upgrade --rollback-on-failure` → smoke tests → rollback on failure |
| `web-deploy.yml` | push to main (web/), tag, manual | Builds SPA → S3 (immutable assets, no-cache `index.html`) → CloudFront invalidation |
| `infra.yml` | PR / push touching `deploy/terraform` | PR: plan dev + prod as PR comments. Main: apply dev → apply prod (approval) |
| `loadtest.yml` | manual | k6 scenario against dev |
| `power.yml` | manual: **start** / **stop** | start: apply dev, build images, install app, upload SPA, smoke test (~30 min). stop: uninstall app and destroy dev (~15 min) |

## Release flow

```
feature branch ─PR─► CI OK + review ─merge─► main
    main ─► Build images (sha-abc1234) ─► Deploy dev ─► smoke tests
    git tag v1.4.0 && git push origin v1.4.0
        ─► Deploy prod (waits for approval) ─► re-tag sha-abc1234 → v1.4.0 ─► helm ─► smoke
```

Roll back: run **Deploy** manually with `environment=prod`, `image_tag=v1.3.2`.

## Conventions the workflows rely on

| Path | Expected |
|---|---|
| `RailBook.slnx` | Solution at repo root |
| `global.json` | Pins SDK and sets `"test": { "runner": "Microsoft.Testing.Platform" }` (CI uses `dotnet test --solution ... --report-trx --coverage`) |
| `src/<Service>/Dockerfile` | Built with the **repo root** as context. Service list lives in `.github/services.json` |
| `<service> migrate` | Each service image runs its own EF migrations (and `--seed`) when started with the `migrate` argument; the chart runs these as Helm pre-upgrade hook Jobs |
| `web/package.json` | Scripts: `lint`, `typecheck`, `test` (Vitest), `build` → `web/dist` |
| `deploy/helm/railbook/` | `values-aws.yaml`, `values-dev.yaml`, `values-prod.yaml`; reads `global.image.registry`, `global.image.tag`, `global.environment` |
| `deploy/scripts/smoke.sh <base-url>` | Exit non-zero on failure |
| `deploy/terraform/envs/{dev,prod}` | Root modules with S3 backend |
| `loadtest/{smoke,search,tatkal}.js` | k6 scripts reading `BASE_URL`, `VUS`, `DURATION` env |

## One-time setup (before phase 8)

### 1. Bootstrap AWS (run once locally, not destroyed by power.yml stop)
`deploy/terraform/bootstrap/` creates resources shared by all environments:
- S3 state bucket + DynamoDB lock table
- ECR repositories `railbook/<service>` (scan on push, lifecycle: keep last 50 `sha-*`, keep all `v*`)
- GitHub OIDC provider `token.actions.githubusercontent.com`
- IAM roles, each trusting only this repo (pass `-var 'github_repository_former_names=["irctc"]'` to keep trusting the name it had before a rename):

| Role (repo/environment variable) | Trust `sub` condition | Permissions |
|---|---|---|
| `AWS_ROLE_BUILD` (repo var) | `repo:Shreyashbhanarkar/irctcdotnet:ref:refs/heads/main` | ECR push/pull |
| `AWS_ROLE_DEPLOY` (env var) | `repo:Shreyashbhanarkar/irctcdotnet:environment:<env>` | ECR pull/put-image, `eks:DescribeCluster` + EKS access entry |
| `AWS_ROLE_WEB` (env var) | `repo:Shreyashbhanarkar/irctcdotnet:environment:<env>` | S3 put/delete on web bucket, CloudFront invalidation |
| `AWS_ROLE_TERRAFORM` (env var) | `repo:Shreyashbhanarkar/irctcdotnet:environment:<env>` | Admin-ish on that env's resources + state |
| `AWS_ROLE_TF_PLAN_DEV` / `_PROD` (repo vars) | `repo:Shreyashbhanarkar/irctcdotnet:pull_request` | ReadOnlyAccess + state bucket read |

### 2. GitHub repository settings
- **Environments:** `dev` (no protection) and `prod` (required reviewers: you; deployment branches/tags: `v*.*.*` and `main`).
- **Repository variables:** `AWS_REGION` (`ap-south-1`), `AWS_ROLE_BUILD`, `AWS_ROLE_TF_PLAN_DEV`, `AWS_ROLE_TF_PLAN_PROD`, optional `DEV_NIGHTLY_TEARDOWN=true`.
- **Environment variables** (set in both `dev` and `prod`): `AWS_ROLE_DEPLOY`, `AWS_ROLE_WEB`, `AWS_ROLE_TERRAFORM`, `EKS_CLUSTER`, `APP_URL`, `WEB_BUCKET`, `CLOUDFRONT_DISTRIBUTION_ID`.
- **Branch protection on `main`:** require PR, 1 approval, required checks `CI OK` + `Quality` jobs, linear history, no force-push.
- **Code scanning:** CodeQL and Trivy SARIF upload run only if the repo is public (or set repo variable `CODEQL_ENABLED=true` with GitHub Advanced Security). Trivy still fails the build on HIGH/CRITICAL findings either way.

No secrets are stored in GitHub: AWS access is OIDC-only, app secrets live in AWS Secrets Manager (synced by External Secrets Operator).

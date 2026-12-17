#!/usr/bin/env bash
# Terraform in a container, run from the current directory inside the repo.
# Uses ~/.aws credentials (AWS_PROFILE is passed through).
#   cd deploy/terraform/bootstrap && ../../../scripts/terraform.sh init
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
REL="${PWD#"$ROOT"}"; REL="${REL#/}"
AWSDIR="$HOME/.aws"; mkdir -p "$AWSDIR"
if command -v cygpath >/dev/null 2>&1; then ROOT="$(cygpath -m "$ROOT")"; AWSDIR="$(cygpath -m "$AWSDIR")"; fi
TTY=""; [ -t 0 ] && [ -t 1 ] && TTY="-it"
MSYS_NO_PATHCONV=1 exec docker run --rm $TTY -v "$ROOT:/repo" -w "/repo/$REL" -v "$AWSDIR:/root/.aws:ro" \
  -v railbook-tfplugins:/root/.terraform.d/plugin-cache -e TF_PLUGIN_CACHE_DIR=/root/.terraform.d/plugin-cache \
  -e AWS_PROFILE -e AWS_REGION hashicorp/terraform:1.13 "$@"

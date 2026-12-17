#!/usr/bin/env bash
# AWS CLI v2 in a container. Credentials/config live in ~/.aws on the host.
#   ./scripts/aws.sh configure sso        ./scripts/aws.sh sts get-caller-identity
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
AWSDIR="$HOME/.aws"; mkdir -p "$AWSDIR"
if command -v cygpath >/dev/null 2>&1; then ROOT="$(cygpath -m "$ROOT")"; AWSDIR="$(cygpath -m "$AWSDIR")"; fi
TTY=""; [ -t 0 ] && [ -t 1 ] && TTY="-it"
MSYS_NO_PATHCONV=1 exec docker run --rm $TTY -v "$AWSDIR:/root/.aws" -v "$ROOT:/aws" -w /aws \
  -e AWS_PROFILE -e AWS_REGION amazon/aws-cli:latest "$@"

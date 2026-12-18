#!/usr/bin/env bash
# Runs npm / npx for the Expo app (mobile/) in a Node container, e.g.
#   ./scripts/mobile.sh npm install
#   ./scripts/mobile.sh npx expo export --platform android
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if command -v cygpath >/dev/null 2>&1; then ROOT="$(cygpath -m "$ROOT")"; fi
MSYS_NO_PATHCONV=1 exec docker run --rm \
  -v "$ROOT:/repo" -w /repo/mobile \
  -v railbook-npm:/root/.npm \
  -e CI=1 -e EXPO_NO_TELEMETRY=1 \
  node:22-bookworm-slim "$@"

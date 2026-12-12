#!/usr/bin/env bash
# Run npm inside the Node 24 container, in web/.
#   ./scripts/npm.sh install
#   ./scripts/npm.sh run dev        (Vite dev server on http://localhost:5173)
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if command -v cygpath >/dev/null 2>&1; then ROOT="$(cygpath -m "$ROOT")"; fi
TTY=""; [ -t 0 ] && [ -t 1 ] && TTY="-it"
MSYS_NO_PATHCONV=1 exec docker run --rm $TTY \
  -v "$ROOT/web:/web" -w /web \
  -v railbook-npm:/root/.npm \
  -p 5173:5173 \
  -e CI="${CI:-}" \
  -e VITE_API_PROXY=http://host.docker.internal:8080 \
  --add-host=host.docker.internal:host-gateway \
  node:24-alpine npm "$@"

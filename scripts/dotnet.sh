#!/usr/bin/env bash
# Run any dotnet CLI command inside the .NET 10 SDK container.
#   ./scripts/dotnet.sh build RailBook.slnx
# NuGet packages are cached in the "railbook-nuget" Docker volume.
# Mounts the Docker socket so Testcontainers-based tests can start containers.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if command -v cygpath >/dev/null 2>&1; then ROOT="$(cygpath -m "$ROOT")"; fi
TTY=""; [ -t 0 ] && [ -t 1 ] && TTY="-it"
MSYS_NO_PATHCONV=1 exec docker run --rm $TTY \
  -v "$ROOT:/src" -w /src \
  -v railbook-nuget:/root/.nuget/packages \
  -v /var/run/docker.sock:/var/run/docker.sock \
  -e DOTNET_NOLOGO=1 -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal \
  --add-host=host.docker.internal:host-gateway \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet "$@"

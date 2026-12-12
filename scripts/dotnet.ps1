# Run any dotnet CLI command inside the .NET 10 SDK container.
#   ./scripts/dotnet.ps1 build RailBook.slnx
# NuGet packages are cached in the "railbook-nuget" Docker volume.
# Mounts the Docker socket so Testcontainers-based tests can start containers.
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
docker run --rm -it `
  -v "${root}:/src" -w /src `
  -v railbook-nuget:/root/.nuget/packages `
  -v /var/run/docker.sock:/var/run/docker.sock `
  -e DOTNET_NOLOGO=1 -e DOTNET_CLI_TELEMETRY_OPTOUT=1 `
  -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal `
  --add-host=host.docker.internal:host-gateway `
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet @args
exit $LASTEXITCODE

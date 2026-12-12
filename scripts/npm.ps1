# Run npm inside the Node 24 container, in web/.
#   ./scripts/npm.ps1 install
#   ./scripts/npm.ps1 run dev        (Vite dev server on http://localhost:5173)
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
docker run --rm -it `
  -v "${root}/web:/web" -w /web `
  -v railbook-npm:/root/.npm `
  -p 5173:5173 `
  -e VITE_API_PROXY=http://host.docker.internal:8080 `
  --add-host=host.docker.internal:host-gateway `
  node:24-alpine npm @args
exit $LASTEXITCODE

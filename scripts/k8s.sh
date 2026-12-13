#!/usr/bin/env bash
# Runs kind / kubectl / helm from the toolbox image (deploy/tools), e.g.
#   ./scripts/k8s.sh kubectl get pods -n railbook
# The container joins the "kind" Docker network once the cluster exists, and
# keeps its kubeconfig in the railbook-kube volume.
set -euo pipefail
cd "$(dirname "$0")/.."

image=railbook/tools:local
if ! docker image inspect "$image" >/dev/null 2>&1; then
  docker build -q -t "$image" deploy/tools >/dev/null
fi

network=()
if docker network inspect kind >/dev/null 2>&1; then
  network=(--network kind)
fi

tty=()
[[ -t 0 && -t 1 ]] && tty=(-it)

repo="$(pwd)"
command -v cygpath >/dev/null && repo="$(cygpath -m "$repo")"

MSYS_NO_PATHCONV=1 exec docker run --rm "${tty[@]}" "${network[@]}" \
  -v /var/run/docker.sock:/var/run/docker.sock \
  -v railbook-kube:/root/.kube \
  -v "$repo:/repo" -w /repo \
  "$image" "$@"

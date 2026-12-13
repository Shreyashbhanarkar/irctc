#!/usr/bin/env bash
# One command from nothing to RailBook on a local kind cluster:
#   ./deploy/kind/up.sh          create/refresh the cluster and install everything
#   ./deploy/kind/up.sh --down   delete the cluster
# Needs only Docker; kind/kubectl/helm run from the toolbox image (scripts/k8s.sh).
set -euo pipefail
cd "$(dirname "$0")/../.."

k8s=./scripts/k8s.sh
cluster=railbook
ns=railbook

if [[ "${1:-}" == "--down" ]]; then
  $k8s kind delete cluster --name "$cluster"
  exit 0
fi

if ! $k8s kind get clusters 2>/dev/null | grep -qx "$cluster"; then
  $k8s kind create cluster --config deploy/kind/cluster.yaml --wait 3m
fi
# Kubeconfig that works from containers on the "kind" network.
$k8s sh -c "kind get kubeconfig --internal --name $cluster > /root/.kube/config"

echo "==> Building images"
docker compose build

echo "==> Loading images into the nodes"
images=$(grep -o '"name": *"[^"]*"' .github/services.json | sed 's|.*"\([^"]*\)"$|railbook/\1:local|')
# shellcheck disable=SC2086
$k8s kind load docker-image --name "$cluster" $images railbook/web:local

echo "==> Cluster add-ons (metrics-server for HPA, KEDA)"
$k8s sh -c "
  helm repo add metrics-server https://kubernetes-sigs.github.io/metrics-server/ >/dev/null 2>&1 || true
  helm repo add kedacore https://kedacore.github.io/charts >/dev/null 2>&1 || true
  helm repo update >/dev/null
  helm upgrade --install metrics-server metrics-server/metrics-server -n kube-system \
    --set 'args={--kubelet-insecure-tls}' --wait --timeout 5m
  helm upgrade --install keda kedacore/keda -n keda --create-namespace --wait --timeout 5m
"

echo "==> Infrastructure (Postgres, Valkey, RabbitMQ, Mailpit)"
$k8s helm upgrade --install infra deploy/helm/railbook-infra -n "$ns" --create-namespace --wait --timeout 5m

echo "==> RailBook"
$k8s helm upgrade --install railbook deploy/helm/railbook -n "$ns" \
  -f deploy/helm/railbook/values-local.yaml --wait --wait-for-jobs --timeout 10m

$k8s kubectl get pods -n "$ns"
echo
echo "App:   http://localhost:8081"
echo "Inbox: http://localhost:8026"

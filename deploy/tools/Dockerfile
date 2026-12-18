# syntax=docker/dockerfile:1
# Kubernetes toolbox, so nothing is installed on the host: kind, kubectl, helm, docker CLI.
# Versions match the deploy workflow (Helm 4) where it matters.

FROM golang:1.25-alpine AS kind
ARG KIND_VERSION=v0.30.0
RUN go install sigs.k8s.io/kind@${KIND_VERSION}

FROM alpine:3.22
ARG HELM_VERSION=v4.3.3
ARG TARGETARCH=amd64
SHELL ["/bin/ash", "-eo", "pipefail", "-c"]
WORKDIR /tmp
# Local-only toolbox: latest Alpine packages are wanted, not pinned ones.
# hadolint ignore=DL3018
RUN apk add --no-cache bash curl docker-cli jq kubectl \
 && curl -fsSLo /tmp/helm.tgz "https://get.helm.sh/helm-${HELM_VERSION}-linux-${TARGETARCH}.tar.gz" \
 && curl -fsSLo /tmp/helm.tgz.sha256sum "https://get.helm.sh/helm-${HELM_VERSION}-linux-${TARGETARCH}.tar.gz.sha256sum" \
 && echo "$(cut -d' ' -f1 helm.tgz.sha256sum)  helm.tgz" | sha256sum -c - \
 && tar -xzf /tmp/helm.tgz -C /tmp && mv "/tmp/linux-${TARGETARCH}/helm" /usr/local/bin/helm \
 && rm -rf /tmp/helm.tgz* "/tmp/linux-${TARGETARCH}"
COPY --from=kind /go/bin/kind /usr/local/bin/kind
WORKDIR /repo

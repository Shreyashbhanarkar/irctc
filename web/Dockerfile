# syntax=docker/dockerfile:1
# Build context: web/

FROM node:24-alpine AS build
WORKDIR /web
COPY package.json package-lock.json ./
RUN --mount=type=cache,target=/root/.npm npm ci --no-audit --no-fund
COPY . .
RUN npm run build

# Unprivileged nginx: runs as uid 101 and listens on 8080.
FROM nginxinc/nginx-unprivileged:1.29-alpine AS runtime
# The base tag lags Alpine security fixes; pick them up at build time.
USER root
RUN apk upgrade --no-cache
# The entrypoint renders templates into conf.d and exports NGINX_LOCAL_RESOLVERS.
ENV NGINX_ENTRYPOINT_LOCAL_RESOLVERS=1 \
    GATEWAY_HOST=gateway
COPY nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /web/dist /usr/share/nginx/html
USER 101
EXPOSE 8080

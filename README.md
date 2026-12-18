# RailBook

Railway reservation system (IRCTC-style) on .NET 10, PostgreSQL, Valkey and RabbitMQ with a React frontend, running on Docker → Kubernetes → AWS EKS.

The timetable is sample data: real station codes, approximate times and fares. Payments go through a built-in mock provider ("RailPay", test mode): you pick success or a declined payment on its checkout page, and it reports back by signed webhook exactly as a real provider would. Tickets and refund notices arrive in Mailpit.

- Architecture and phases: [PLAN.md](PLAN.md)
- CI/CD: [docs/ci-cd.md](docs/ci-cd.md)

## Run it

Only Docker is required. No .NET SDK on the host.

```powershell
docker compose up -d --build
```

| URL | What |
|---|---|
| http://localhost:3000 | Web app |
| http://localhost:8080/api | API gateway |
| http://localhost:18888 | Traces / metrics / logs dashboard |
| http://localhost:15672 | RabbitMQ (railbook / railbook_local) |
| http://localhost:8025 | Mailpit inbox (emails sent by the app) |
| localhost:5432 | Postgres (railbook / railbook_local) |

Stop with `docker compose down`, wipe data with `docker compose down -v`.

Database migrations run automatically: each service image has a `migrate` command, and compose runs it as a one-shot container before the service starts (catalog also loads the sample timetable).

## Build & test (in containers)

```powershell
./scripts/dotnet.ps1 build RailBook.slnx
./scripts/dotnet.ps1 test --solution RailBook.slnx
./scripts/npm.ps1 test -- --run
./scripts/npm.ps1 run lint
```

`scripts/dotnet.ps1` runs any `dotnet` command inside the .NET 10 SDK image (cached NuGet volume, Docker access for Testcontainers). `scripts/npm.ps1` runs `npm` in `web/` inside Node 24. Use the `.sh` versions from Git Bash.

Frontend with hot reload (needs the compose stack running for the API):

```powershell
./scripts/npm.ps1 run dev
```

then open http://localhost:5173.

## Waiting room

The queue only runs during the Tatkal openings (09:55–10:30 and 10:55–11:30 IST). To try it at any time:

```powershell
$env:WAITING_ROOM_ALWAYS_ON='true'; docker compose up -d waitingroom gateway
```

Load test (needs the room open; the sign-up limit is raised because every virtual user registers from one IP):

```powershell
$env:WAITING_ROOM_ALWAYS_ON='true'; $env:AUTH_PER_MINUTE_PER_IP='100000'; docker compose up -d waitingroom gateway
```

```powershell
Get-Content loadtest/waiting-room.js | docker run --rm -i --add-host=host.docker.internal:host-gateway -e BASE_URL=http://host.docker.internal:3000 -e VUS=300 grafana/k6 run -
```

## Observability and load tests

```powershell
docker compose -f compose.yaml -f deploy/observability/compose.yaml up -d --build
```

Services export OTLP to a collector that feeds Prometheus (metrics, alert rules in `deploy/observability/alerts.yml`), Loki (logs) and Tempo (traces). Grafana at http://localhost:3001 opens on the **RailBook overview** dashboard: traffic, 5xx ratio and p95 per service, bookings by quota and status, hold outcomes, waiting-room depth and admission rate, payments, emails and RabbitMQ queues, plus recent warnings and errors. Without the overlay, telemetry goes to the Aspire dashboard (http://localhost:18888).

k6 scenarios live in `loadtest/` (`smoke`, `search`, `tatkal`, `waiting-room`) and read `BASE_URL`, `VUS` and `DURATION`:

```powershell
docker run --rm -v "${PWD}/loadtest:/scripts" --add-host=host.docker.internal:host-gateway -e BASE_URL=http://host.docker.internal:3000 -e VUS=100 grafana/k6 run /scripts/search.js
```

Measured numbers and tuning notes: [docs/performance.md](docs/performance.md).

## Kubernetes (kind)

The same images run on a local three-node kind cluster through the Helm chart used on EKS. Only Docker is needed; kind, kubectl and Helm run from a toolbox image (`deploy/tools`).

```powershell
bash deploy/kind/up.sh
```

That builds the images, loads them into the nodes, installs metrics-server and KEDA, the local infrastructure chart (Postgres, Valkey, RabbitMQ, Mailpit) and RailBook. The app is at http://localhost:8081 and the inbox at http://localhost:8026. Run any tool with `bash scripts/k8s.sh kubectl get pods -n railbook`; remove the cluster with `bash deploy/kind/up.sh --down`.

## AWS

Terraform for dev and prod (VPC, EKS, RDS, ElastiCache, Amazon MQ, CloudFront + WAF, Secrets Manager, GitHub OIDC roles) is in [deploy/terraform](deploy/terraform/README.md), with the setup steps and costs. Deploys run from GitHub Actions; nothing is applied from a laptop after bootstrap.

**Start / stop dev with one click:** GitHub → Actions → **Power (dev on AWS)** → Run workflow → `start` (about 30 min; the app URL is in the run summary) or `stop` (destroys everything except images and Terraform state, so idle cost is about $0).

## Layout

```
src/BuildingBlocks   shared: telemetry, health, errors, EF Core setup, JWT auth, migrate command
src/Gateway          YARP gateway: routing, token validation, per-user/IP rate limiting
src/Identity         register, login, rotating refresh tokens, JWKS
src/Catalog          stations, trains, timetable search, fares
src/Booking          seat inventory (segment-aware), holds, PNR, availability, RAC/waitlist, cancellation
src/Booking.Worker   hold expiry, waitlist promotion, chart preparation
src/Payment          payments, mock provider + hosted checkout, signed webhooks, refunds
src/WaitingRoom      Tatkal waiting room: FIFO tickets in Valkey, admission passes
src/Notification     ticket, status-change, cancellation and refund emails (RabbitMQ consumer, SMTP)
src/Messaging        event contracts + MassTransit/RabbitMQ setup with the EF Core outbox/inbox
web/                 React (JavaScript) + Vite frontend, served by nginx
tests/               xUnit v3 tests; integration tests use Testcontainers (Postgres, Valkey)
loadtest             k6 load tests (smoke, search, tatkal, waiting-room)
deploy/docker        local container config
deploy/helm          railbook chart (all services) + railbook-infra (local Postgres/Valkey/RabbitMQ/Mailpit)
deploy/kind          local cluster config and bring-up script
deploy/terraform     AWS: bootstrap, per-environment module, dev/prod roots
deploy/scripts       post-deploy smoke test
.github/workflows    CI/CD
```

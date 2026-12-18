# RailBook — IRCTC-style Reservation System

Build plan for a railway reservation system on **.NET 10 + PostgreSQL**, running in **Docker**, orchestrated by **Kubernetes**, deployed to **AWS (EKS)**, designed to survive a Tatkal-style 10:00 AM traffic spike.

> Working name is "RailBook" — we should not use the IRCTC name/logo in the UI.

---

## 1. Scope

### In scope (v1)
| # | Feature | Notes |
|---|---------|-------|
| 1 | Register / login | JWT access + refresh tokens, Argon2id password hashing |
| 2 | Station & train search | From/To/Date, class filter, availability per class |
| 3 | Seat availability | **Segment-aware** (a seat freed between stations B→C can be sold) |
| 4 | Booking | Up to 6 passengers, quota (General / Tatkal / Ladies / Senior) |
| 5 | Seat hold | 10-minute hold while payment is pending, auto-release on expiry |
| 6 | Payment | Mock gateway first; Razorpay **test mode** as an adapter later |
| 7 | PNR | Generate, look up status |
| 8 | Cancellation + refund | Refund rules by time-to-departure |
| 9 | Waitlist / RAC | Auto-promotion when a confirmed seat is cancelled |
| 10 | Notifications | Email (SES / MailHog locally); SMS stubbed |
| 11 | Virtual waiting room | Gate Tatkal traffic, show queue position + ETA |
| 12 | Admin | Add trains, coaches, schedules, open quotas |

### Out of scope (v1)
Real payment money, real SMS, Aadhaar/KYC, meal/e-catering, chart preparation edge cases, mobile apps.

---

## 2. Architecture

```
                     ┌──────────────┐
  Browser ──────────►│  CloudFront  │── static SPA (S3)
                     └──────┬───────┘
                            │ /api/*
                     ┌──────▼───────┐
                     │  ALB (AWS LB │
                     │  Controller) │
                     └──────┬───────┘
                            │                         EKS cluster
   ┌────────────────────────▼──────────────────────────────────────────┐
   │  gateway (YARP)  — auth check, rate limit, routing, waiting-room   │
   │      │            gate for /booking/* when Tatkal window is open   │
   │      ├──► identity      ──► pg: identity schema                    │
   │      ├──► catalog       ──► pg: catalog schema (read replica)      │
   │      ├──► booking       ──► pg: booking schema   + Redis (holds)   │
   │      ├──► payment       ──► pg: payment schema                     │
   │      └──► waitingroom   ──► Redis (sorted set queue)               │
   │                                                                    │
   │  notification (worker)  ◄── RabbitMQ ◄── outbox from each service  │
   │  hold-expiry  (worker)                                             │
   └────────────────────────────────────────────────────────────────────┘
        │                │                     │
   RDS PostgreSQL    ElastiCache Redis     Amazon MQ (RabbitMQ)
   Multi-AZ + 1 read replica
```

### Services (6 + 2 workers)

I deliberately **merged** some boxes from the handbook. "Seat Inventory" and "Booking" are one service: seat allocation and booking creation must commit in the **same Postgres transaction**, and splitting them forces a distributed saga onto the hottest path for no benefit. "Train & Schedule" + "Search" become `catalog`.

| Service | Responsibility | Scales on |
|---|---|---|
| `gateway` | YARP reverse proxy, JWT validation, per-user/IP rate limiting, waiting-room admission check | CPU / RPS |
| `identity` | Signup, login, refresh (RS256 JWT, rotating httpOnly refresh cookie), profile, JWKS | CPU |
| `catalog` | Stations, trains, routes, schedules, search, cached availability | CPU (read-heavy, Redis-cached) |
| `booking` | Seat inventory, holds, booking, PNR, cancellation, waitlist promotion | CPU + p95 latency |
| `payment` | Payment intents, gateway adapter, webhooks, refunds | CPU |
| `waitingroom` | Issue queue tokens, report position, admit K users/sec | CPU |
| `notification` (worker) | Consume events → email/SMS | Queue depth (KEDA) |
| `booking-worker` | Release expired holds, promote RAC/WL, prepare charts | Fixed 2 replicas |

### Shared building blocks (`src/BuildingBlocks`)
- Transactional **outbox** (EF Core) → RabbitMQ, so "booking confirmed" is never lost or sent twice
- OpenTelemetry tracing/metrics/logging, health checks (`/health/live`, `/health/ready`)
- ProblemDetails error contract, idempotency-key middleware (payments, booking confirm)

---

## 3. The hard parts — how they're solved

### 3.1 No double booking (correctness)
Postgres is the only source of truth for seats. Each booking claims its seats inside one transaction:

1. **Fast pass:**
   ```sql
   SELECT coach, seat_no, berth FROM seat_inventory
   WHERE journey_id = $1 AND class = $2 AND quota = $3
     AND (booked_mask & $segmentMask) = 0
   ORDER BY coach = ANY($groupCoaches) DESC, (berth = $preference) DESC, coach_order, seat_no
   LIMIT $count
   FOR UPDATE SKIP LOCKED;
   UPDATE seat_inventory SET booked_mask = booked_mask | $segmentMask ...;
   ```
   `SKIP LOCKED` means concurrent bookers grab *different* seats instead of queuing on the same row. This is what makes Tatkal throughput possible.
2. **Waiting pass (only on a shortfall):** a skipped row may be locked by someone booking a *different, non-overlapping* leg. So before answering "not available", a fresh transaction runs the same query without `SKIP LOCKED`. It waits for those locks, and Postgres re-checks each row against its committed mask. Deadlocks between waiting claims are retried.
3. The booking row is inserted in the same transaction, with a unique `(user_id, idempotency_key)` index, so a retried request returns the original booking instead of booking twice.

Proven by `ConcurrencyTests`: 500 parallel requests for 72 berths sell exactly 72 with 0 duplicates. Disjoint legs fill the coach once per leg (144 tickets on 72 berths). Overlapping legs never exceed 72.

*Dropped from the original design:* a Redis `SET NX` per-seat hold in front of Postgres. Keys cannot express overlapping segments (A→C and B→D share no key but do conflict). It would also be a second source of truth to keep in sync. Valkey stays for the waiting room and caching.

**Segment-aware inventory:** each seat row per journey stores a `bigint booked_mask` where bit *i* = segment between stop *i* and *i+1*. Booking Pune→Nagpur sets only those bits. Availability = popcount over the mask — cheap and index-friendly.

### 3.2 Tatkal spike (availability)
- At T-5 min the `waitingroom` turns on for the openings at 10:00 (AC) and 11:00 (non-AC) IST and stays up for 30 min. Arrivals during the lead-in queue by arrival order; nobody is let through before the opening.
- Joining takes the next **ticket number** from a Valkey counter; a per-window hash maps account → ticket, so one account holds one place and re-joining (refresh, second tab) returns the same ticket. Everything is O(1); there is no sorted set to rank.
- Admission is a single **watermark**: a Lua script moves it forward by **K** once per wall-clock second (`SET tick:{second} NX` makes that exactly once across replicas) and never past the last ticket issued. Ticket ≤ watermark means admitted, so admission is strictly FIFO by construction.
- An admitted user gets an **admission pass**: `HMAC-SHA256(userId | windowId | expiry)`, 10 minutes. The gateway checks it statelessly on `POST /api/bookings` (route metadata `Admission: required`) only while a window is open, and rejects with `403 admission_required` otherwise. No lookups on the hot path.
- UI: the booking page sends users to `/queue` when the room is open; the queue screen polls at the interval the server returns (5 s, 2 s near the front), shows position, ETA = time-to-opening + position / K, and returns to the booking form on admission.
- Bots: gateway token bucket per account (or per IP when anonymous), plus sliding-window limits per route: sign-in/sign-up per IP, booking creation per account, queue joins per account.
- `loadtest/waiting-room.js` (k6) checks no 5xx, every user admitted, and FIFO (people-ahead never grows). Local run, 300 VUs at K=50: 0 failures, 0 out of order, position poll p95 123 ms. The 50k-user run is part of phase 9 against EKS.

### 3.3 Hold expiry & waitlist
- Hold is `hold_expires_at` on the booking row (10 min). The `booking-worker` locks `status='PENDING_PAYMENT' AND hold_expires_at <= now` rows with `FOR UPDATE SKIP LOCKED`, frees their bits and promotes the queue in the same transaction. The API process runs no background jobs.
- Confirm and expiry are conditional updates on the same row (`WHERE status='PENDING_PAYMENT' AND hold_expires_at > now`), so a late payment can never resurrect an expired hold.

How waitlist, RAC and cancellation are built (phase 4):
- **RAC berths.** The first N side-lower berths per coach (`Inventory:RacBerths:{class}`) are stored as two `seat_inventory` rows (quota `RC`, `share` 1 and 2), so two RAC passengers share one berth with the same segment-mask logic as everything else.
- **Queue.** When a GN/TQ request falls short, the transaction rolls back and a new one takes `pg_advisory_xact_lock(queue:{journey}:{class})` *first*, then claims berths, then RAC halves (GN only), then WL places numbered from the `waitlist_queue` sequence. Requests past `WaitlistLimit` get `409 waitlist_full`. `onlyIfConfirmed` turns a shortfall into a plain "not available".
- **Promotion.** Any release (cancel, expired hold, chart) runs under the same queue lock: RAC passengers are offered berths first, then WL passengers berths or RAC halves, in `queue_no` order; positions are renumbered with a window function. Paid bookings get `BookingStatusChanged` → email. The worker re-runs promotion every minute as a safety net.
- **Cancellation** (per passenger, IRCTC rules simplified): confirmed ≥48 h before departure pays a flat class charge (₹60–240); 48–12 h max(flat, 25%); 12 h to chart max(flat, 50%); after chart (4 h) not allowed; confirmed Tatkal gets no refund; RAC/WL pay ₹60 clerkage until 30 min before departure. `GET /bookings/{pnr}/cancellation` quotes, `POST /bookings/{pnr}/cancel` locks the booking row, releases, records a `cancellations` row and publishes `BookingCancelled` → payment issues a partial refund keyed `cancel:{id}` (`payment.refunds`, status `PARTIALLY_REFUNDED`) → email.
- **Chart.** At chart time the worker cancels passengers still waitlisted on paid bookings with a full refund.

### 3.4 Payment consistency
`PENDING_PAYMENT → CONFIRMED | FAILED | EXPIRED`. Payment success webhook is idempotent (keyed on gateway `txn_id`). If payment succeeds *after* the hold expired → automatic refund event, never a ghost ticket.

How it is built (phase 3):
- **Provider boundary.** `payment` talks to a provider only through `IPaymentGateway` plus signed webhooks. Locally that provider is an in-process mock ("RailPay") with its own orders table and a hosted checkout page at `/pay/{orderId}`; it reports outcomes only by webhook, so swapping in Razorpay/Stripe changes one adapter. Webhooks carry `X-RailPay-Signature: t=…,v1=HMAC-SHA256(secret, "t.body")`; the raw body is verified (constant-time, 5-minute tolerance) before it is parsed.
- **No lost or phantom events.** Every service publishes through the MassTransit EF Core **transactional outbox**: the event row commits in the same Postgres transaction as the state change, and a relay delivers it to RabbitMQ. Consumers run behind an **inbox** (dedupe by message id) plus conditional updates, so redelivery is harmless.
- **Flow.** webhook `payment.captured` → `payments.status CREATED→SUCCEEDED` + `PaymentSucceeded` → booking confirms with one conditional update (`PENDING_PAYMENT`, hold not expired, amount = fare) + `BookingConfirmed` → notification emails the ticket. If the update matches nothing, booking publishes `BookingPaymentRejected` → payment locks the row (`FOR UPDATE`), refunds once, publishes `PaymentRefunded` → refund email.
- **Notification** has no database: it remembers sent emails in Valkey (`notification:sent:{key}`, 7 days). It checks before sending and records after, so a crash between the two can send a duplicate but never drops an email.
- MassTransit stays on **v8** (Apache-2.0); v9 is commercially licensed, so Dependabot ignores its major updates.

---

## 4. Data model (PostgreSQL 17)

One RDS instance, **one schema per service** (no cross-schema joins in code; easy to split later).

```
identity.users(id uuid pk, email citext unique, mobile unique, password_hash, created_at)
identity.refresh_tokens(...)
identity.saved_passengers(...)

catalog.stations(id, code unique, name, zone)
catalog.trains(id, number unique, name, type)
catalog.train_stops(train_id, seq, station_id, arr, dep, day_offset, distance_km)   -- route
catalog.coaches(id, train_id, coach_no, class, seat_count)
catalog.fares(train_id, class, base_per_km, tatkal_surcharge ...)

booking.journeys(id, train_id, journey_date, status)              -- one row per train-run
booking.seat_inventory(journey_id, coach_no, seat_no, share, berth, quota, booked_mask bigint)
      PK(journey_id, coach_no, seat_no, share); idx(journey_id, quota)   -- share 1/2 = RAC halves
booking.bookings(id, pnr unique, user_id, journey_id, from_seq, to_seq, class, quota,
                 status, hold_expires_at, total_fare, created_at, version)
booking.booking_passengers(id, booking_id, name, age, gender, coach_no, seat_no, share,
                           status, position, booked_status, booked_position, queue_no)
booking.cancellations(id, booking_id, passengers int[], charge, refund, reason, created_at)
booking.outbox(...)

payment.payments(id, booking_id, amount, gateway, txn_id unique, status, created_at)
payment.refunds(id, payment_id, key unique, amount, gateway_refund_id, reason, created_at)
```
- Migrations: EF Core migrations, run by each service image's `migrate` command as a **Kubernetes Job** before rollout (never on app startup).
- `seat_inventory` partitioned by `journey_date` month; old partitions detached → archived to S3.
- Seed data: ~50 real-ish stations, ~30 trains, 120 days of journeys generated.

---

## 5. Tech stack

| Layer | Choice | Why |
|---|---|---|
| API | .NET 10 (LTS), ASP.NET Core Minimal APIs, EF Core 10 + Npgsql, Dapper for the hot seat query | LTS, fast, raw SQL where it matters |
| Gateway | YARP | .NET-native, in-process rate limiting |
| Messaging | RabbitMQ + MassTransit v8 (Apache-2.0) | Outbox support, works locally and on Amazon MQ |
| Cache / locks / queue | Redis 7 (StackExchange.Redis) | Holds, waiting room, availability cache |
| Validation | FluentValidation | |
| Tests | xUnit, Testcontainers (real Postgres/Redis), WebApplicationFactory | Concurrency tests need a real DB |
| Load test | k6 | Scripted 10:00 AM Tatkal scenario |
| Frontend | React + JavaScript + Vite, TanStack Query, React Router, CSS Modules + design tokens | See §6 |
| Containers | Multi-stage Dockerfiles, `chiseled` .NET runtime images (non-root, ~100MB) | Small, secure |
| Local | Docker Compose (all services + pg + redis + rabbit + mailhog) | One command dev |
| K8s packaging | Helm chart (one chart, per-service values) | |
| IaC | Terraform | VPC, EKS, RDS, ElastiCache, MQ, ECR, S3, CloudFront |
| CI/CD | GitHub Actions (OIDC to AWS, no long-lived keys) → ECR → Helm deploy | |
| Observability | OpenTelemetry → Prometheus + Grafana + Loki (in-cluster), CloudWatch for AWS infra | |

---

## 6. UI — professional, not "AI slop"

The reference is booking tools people use under pressure (airline GDS screens, Deutsche Bahn, Trainline), not a landing page.

**Rules**
- No gradients, glassmorphism, emoji, illustrated hero sections, or floating blob shapes.
- Neutral palette (slate greys) + **one** brand colour (deep navy) + semantic colours only for state: green = available, amber = RAC/WL, red = not available.
- Typography: Inter (UI) + tabular figures for times, fares, seat numbers. 14px base, dense tables.
- 4px spacing grid, 6px radius max, 1px borders instead of shadows.
- Information-dense search results: one row per train, departure/arrival/duration aligned in columns, class chips with live availability (`AVL 42`, `RAC 12`, `WL 37`), fare on hover/expand.
- Keyboard-first: station autocomplete with arrow keys, `Enter` to search, focus rings visible. WCAG AA contrast.
- Skeleton loaders, explicit error states with retry, no spinners-forever.
- Hand-built component set (~20 components: Button, Input, Combobox, DatePicker, Table, Tabs, Badge, Dialog, Toast, Stepper…). No off-the-shelf "template" look.

**Screens:** Search → Results → Passenger details → Review & pay (hold countdown visible) → Ticket/PNR · My bookings · PNR status · Waiting room · Login/Register · Admin (trains, schedules, quotas).

How it is held to that (phase 5):
- `src/styles/tokens.test.js` checks every text/background token pair the components use against WCAG AA (4.5:1); a runtime scan of each screen found no text below AA.
- Every route sets its own `<title>`, focus moves to `<main>` after client-side navigation, and there is a skip link.
- Anonymous page loads make no failing requests: `/api/auth/refresh` answers `204` when there is no session cookie.
- Passenger tables collapse into labelled cards under 640px so status and berth never hide behind a sideways scroll.
- *Deferred:* the Admin screens need catalog write APIs and an admin role. They are not part of the v1 booking journey and are left for after phase 9.

---

## 7. Repository layout

```
/src
  /BuildingBlocks        shared: outbox, otel, auth, problem details
  /Gateway
  /Identity
  /Catalog
  /Booking               (+ Booking.Worker for hold-expiry)
  /Payment
  /WaitingRoom
  /Notification
/web                     React app
/tests
  /Booking.Tests         incl. 500-parallel-request no-double-booking test
  /...
/deploy
  /docker                compose files
  /helm/railbook         chart + values-{local,aws,dev,prod}.yaml
  /helm/railbook-infra   local Postgres/Valkey/RabbitMQ/Mailpit for kind
  /kind                  cluster config + up.sh
  /tools                 kind/kubectl/helm toolbox image
  /terraform             modules: vpc, eks, rds, redis, mq, ecr, cdn
/loadtest                k6 scripts (smoke, search, tatkal, waiting-room)
/.github/workflows
```

---

## 8. AWS deployment & scaling

| Concern | AWS service | Config (prod-like) |
|---|---|---|
| Compute | EKS 1.3x, managed node group + **Karpenter** | On-demand base + Spot for stateless pods |
| Pod scaling | HPA (CPU / custom RPS metric), **KEDA** for queue workers | `booking` min 3 → max 30 |
| Pre-scaling | KEDA cron scaler | Scale booking/gateway/waitingroom up at 09:50, down at 10:30 |
| Database | RDS PostgreSQL Multi-AZ + 1 read replica, RDS Proxy | Catalog reads hit replica |
| Cache | ElastiCache Redis (cluster mode off, 1 replica) | |
| Messaging | Amazon MQ for RabbitMQ | |
| Ingress | AWS Load Balancer Controller → ALB, ACM TLS | |
| Frontend | S3 + CloudFront | |
| Secrets | AWS Secrets Manager + External Secrets Operator | No secrets in Git/Helm values |
| Registry | ECR with image scanning | |
| Edge protection | AWS WAF on ALB/CloudFront (rate rules, bot control) | |
| DNS | Route 53 | Optional — needs a domain |

**Chart (`deploy/helm/railbook`, phase 7).** One chart for every service: each entry under `services:` renders a Deployment, Service, PDB and either an HPA or, with KEDA, a ScaledObject (CPU + the Tatkal cron pre-scale; notification scales on RabbitMQ queue depth). Migrations are `pre-install/pre-upgrade` hook Jobs running the service image with `migrate`; credentials come from one Secret (rendered locally, External Secrets on AWS) created by an earlier hook. Pods run non-root with a read-only root filesystem, dropped capabilities, `RuntimeDefault` seccomp, no service-account token, startup/readiness/liveness probes, a `preStop` drain and spread across nodes and zones. `deploy/helm/railbook-infra` provides Postgres/Valkey/RabbitMQ/Mailpit on kind only. CI lints every values combination and validates the rendered manifests with kubeconform.

**Terraform (`deploy/terraform`, phase 8).** `bootstrap/` (once per account: state bucket + lock table, ECR, GitHub OIDC and the build/plan/apply roles), `modules/railbook/` (one environment) and `envs/{dev,prod}`. Edge: CloudFront serves the SPA from S3 and sends `/api/*` to an ALB that only accepts CloudFront's origin-facing ranges plus a secret header; WAF (per-IP rate rule + AWS managed rules) sits on CloudFront. The ALB's target group is Terraform's, and the chart's `TargetGroupBinding` attaches gateway pods to it, so no DNS name has to be fed back from the cluster. Terraform generates every credential into one Secrets Manager secret; External Secrets (Pod Identity, read access to that secret only) copies it into the cluster; a `db-init` hook creates the per-service Postgres roles on RDS before migrations. The gateway trusts two proxy hops on AWS (`ForwardedHeaders__ForwardLimit=2`), so per-IP limits see the real client. Setup steps and costs: `deploy/terraform/README.md`. CI runs `terraform fmt`/`validate` on every root. Nothing here has been applied to an AWS account yet.

**Resilience:** PodDisruptionBudgets, topology spread across 3 AZs, readiness gates, graceful shutdown, Polly retry + circuit breaker on inter-service calls, rolling deploys.

**Cost warning (honest numbers, ap-southeast-2, approx/month):** EKS control plane ~$73, 2–3 small nodes ~$60–120, RDS Multi-AZ t4g.medium ~$100+, ElastiCache ~$25, Amazon MQ ~$25+, NAT gateway ~$35 + data, ALB ~$20. **≈ $350–450/month if left running.** Plan: a `dev` Terraform profile (single-AZ, single NAT, smaller instances, ~$150) and a `terraform destroy` script. Spin up for demos and load tests, tear down after.

---

## 9. CI/CD pipeline (GitHub Actions)

> Implemented in `.github/workflows/`; setup steps and conventions in [docs/ci-cd.md](docs/ci-cd.md).

### Branching & environments
- Trunk-based: short-lived feature branches → PR → `main`. Branch protection: PR required, CI green, 1 review, linear history.
- Environments: **local** (Compose / kind) → **dev** (EKS, auto-deploy on merge to `main`) → **prod** (EKS, deploy on git tag `v*.*.*` with a manual approval gate via GitHub Environments).
- AWS auth via **GitHub OIDC → IAM role** per environment. No AWS keys stored in GitHub.

### Workflows (`.github/workflows/`)

| Workflow | Trigger | What it does |
|---|---|---|
| `ci.yml` | every PR + push to `main` | Path-filtered matrix per service → restore (cached NuGet) → `dotnet build -warnaserror` → unit tests → integration tests with Testcontainers (real Postgres/Redis/RabbitMQ) → coverage report on PR. Web: `npm ci` → lint → typecheck → Vitest → build. |
| `quality.yml` | every PR | `dotnet format --verify-no-changes`, ESLint/Prettier, Helm lint + `kubeconform` on rendered manifests, `terraform fmt/validate` + `tflint`, Hadolint on Dockerfiles |
| `security.yml` | PR + nightly | CodeQL (C#, TS), `dotnet list package --vulnerable`, `npm audit`, Trivy filesystem + image scan (fail on HIGH/CRITICAL with fix available), Gitleaks secret scan, Trivy IaC scan (Terraform, Helm, Dockerfiles) |
| `build-images.yml` | push to `main`, tags | Build only changed services (Buildx, GHA layer cache) → tag `sha-<short>` (+ `vX.Y.Z` on tags) → push to ECR → Trivy image scan → **cosign** sign + SBOM (Syft) attached |
| `deploy.yml` | after `build-images` on `main` (dev), on tag with approval (prod) | Run EF migrations as a K8s Job and wait → `helm upgrade --install --atomic --wait` with the new image tags → smoke tests (health + search + book-on-test-train) → auto **rollback** (`--atomic`) on failure → post status to the PR/commit |
| `web-deploy.yml` | changes under `/web` | Build SPA → sync to S3 (hashed assets long-cache, `index.html` no-cache) → CloudFront invalidation of `/index.html` |
| `infra.yml` | changes under `/deploy/terraform` | PR: `terraform plan` posted as PR comment. Merge: `terraform apply` for dev; prod apply needs manual approval. Remote state in S3 + DynamoDB lock |
| `loadtest.yml` | manual (`workflow_dispatch`) | Runs k6 Tatkal scenario against dev from an in-cluster k6 Job, uploads results as artifact |
| `teardown.yml` | manual + optional nightly schedule for dev | `terraform destroy` of the dev stack to control cost |

### Pipeline flow
```
PR opened ─► ci + quality + security ──(all green + review)──► merge to main
                                                                   │
                         build-images (changed services) ◄─────────┘
                                   │  push to ECR, scan, sign
                                   ▼
                         deploy → dev  (migrate Job → helm --atomic → smoke)
                                   │
           git tag v1.2.0 ─────────┤
                                   ▼
                    manual approval (GitHub Environment "prod")
                                   ▼
                         deploy → prod (same artifacts, same steps)
```

### Rules
- **Build once, promote the same image** (by digest) from dev to prod — prod never rebuilds.
- Migrations must be backward compatible (expand → deploy → contract) so rolling deploys and rollbacks are safe.
- Every image is non-root, scanned and signed; the cluster only pulls from our ECR.
- Pipeline speed target: PR CI < 8 min via path filters, NuGet/npm caching and parallel jobs.
- Dependabot for NuGet, npm, Docker base images, GitHub Actions and Terraform providers (weekly, grouped).

> Optional later: switch the deploy step to **Argo CD** (GitOps — pipeline bumps image tags in a `deploy` repo/folder, Argo syncs the cluster). The plan starts with Helm-from-Actions because it's simpler to run and debug; Argo CD becomes worth it once there are several environments or people.

---

## 10. Delivery phases

Each phase ends with something runnable and committed.

| Phase | Deliverable | Done when |
|---|---|---|
| **0. Foundation** ✅ | Solution skeleton, BuildingBlocks, Docker Compose infra, CI build+test | `docker compose up` brings up pg/redis/rabbit; `ci.yml`, `quality.yml`, `security.yml` green on PRs; Dependabot + branch protection on |
| **1. Identity + Catalog** ✅ | Auth, stations/trains/routes, search API, seed data | Search Pune→Delhi returns trains via gateway |
| **2. Booking core** ✅ | Seat inventory, segment masks, holds, PNR, booking API | Concurrency test: 500 parallel bookings on 72 seats → exactly 72 confirmed, 0 duplicates |
| **3. Payment + Notification** ✅ | Mock gateway, webhooks, outbox → RabbitMQ → email | Book → pay → email in Mailpit; late payment auto-refunds |
| **4. Cancel / Waitlist / RAC** ✅ | Cancellation, refund rules, WL promotion, hold-expiry worker | Cancelling a confirmed seat promotes WL1 |
| **5. Frontend** ✅ | Design system + all screens | Full journey in browser, no console errors, AA contrast |
| **6. Waiting room + rate limits** ✅ | Queue service, gateway admission, UI queue screen | k6: 50k virtual users at 10:00, no 5xx, fair FIFO admission |
| **7. Kubernetes** ✅ | Helm chart, run on local kind cluster, HPA/KEDA, migrations Job | `helm install` on kind → working app |
| **8. AWS + CD** (written and validated; needs an AWS account to apply) | Terraform, OIDC roles, `build-images`, `deploy`, `web-deploy`, `infra`, `teardown` workflows, External Secrets, WAF | Merge to `main` auto-deploys to dev; tag deploys to prod after approval; failed smoke test auto-rolls back |
| **9. Observability + load test on AWS** ✅ locally (EKS run pending an AWS account) | OTel collector → Prometheus/Loki/Tempo/Grafana (`deploy/observability`), RailBook dashboard + alert rules, business metrics, k6 `smoke`/`search`/`tatkal`, `docs/performance.md` | Documented RPS / p95 / scaling behaviour |

---

## 11. Prerequisites on your machine

Found: Docker 29.8, kubectl 1.36, Node 26. **Missing:**
- **.NET 10 SDK** — `winget install Microsoft.DotNet.SDK.10`
- **AWS CLI v2** — `winget install Amazon.AWSCLI` (needed from phase 8)
- **Terraform** — `winget install Hashicorp.Terraform` (phase 8)
- **Helm** + **kind** — `winget install Helm.Helm Kubernetes.kind` (phase 7)
- An AWS account with billing alerts set (phase 8)

---

## 12. Open decisions (defaults chosen, change if you disagree)

1. **Frontend:** React + Vite (default) vs Angular vs Blazor. React has the best ecosystem for a hand-built design system; Blazor keeps everything in C# but is weaker for this kind of UI.
2. **Messaging:** RabbitMQ (default, cheaper on AWS) vs Kafka/MSK (~$200+/mo extra, overkill at this event volume).
3. **Region:** `ap-southeast-2` (Sydney). Mumbai was the first choice, but the AWS account's organization policy only allows Sydney.
4. **Name/brand:** "RailBook" placeholder.

# RailBook (irctcdotnet)

> **Reviewers:** start with the [user guide](docs/USER_GUIDE.md): demo accounts for every role (password `Demo@2026`), booking walkthrough, test payments, admin panel and the Android app.

Railway reservation system (IRCTC-style) on .NET 10, PostgreSQL, Valkey and RabbitMQ with a React frontend, running on Docker → Kubernetes → AWS EKS.

- **Search & book:** a segment-aware seat inventory with RAC and waitlist, 10-minute seat holds and PNRs.
- **Tatkal:** a virtual waiting room keeps the opening rush fair.
- **Payments:** Razorpay (Orders + Checkout, signature-verified, refunds through the API), or a built-in mock provider when no keys are set.
- **Admin panel:** bookings, payments, users and roles, and the timetable.
- **Email:** tickets, status changes and refunds go out by email (Mailpit locally, SES on AWS).

The timetable is sample data: real station codes, approximate times and fares.

- Architecture decisions and phases: [PLAN.md](PLAN.md)
- Docs: [API reference](docs/API.md) · [Website manual](docs/MANUAL_WEB.md) · [Android app manual](docs/MANUAL_MOBILE.md) · [User guide](docs/USER_GUIDE.md)
- CI/CD: [docs/ci-cd.md](docs/ci-cd.md) · Performance: [docs/performance.md](docs/performance.md) · AWS: [deploy/terraform/README.md](deploy/terraform/README.md)

---

## Contents

1. [Run it locally](#run-it-locally)
2. [Architecture](#architecture)
3. [How a booking works](#how-a-booking-works)
4. [Payments (Razorpay)](#payments-razorpay)
5. [Admin panel](#admin-panel)
6. [API routes](#api-routes)
7. [Frontend routes](#frontend-routes)
8. [Events](#events)
9. [Configuration](#configuration)
10. [Build & test](#build--test)
11. [Waiting room, observability, load tests](#waiting-room)
12. [Kubernetes and AWS](#kubernetes-kind)
13. [Repository layout](#repository-layout)

---

## Run it locally

Only Docker is required. No .NET SDK or Node on the host.

```powershell
Copy-Item .env.example .env   # then put your Razorpay test keys and admin login in .env
docker compose up -d --build
```

| URL | What |
|---|---|
| http://localhost:3000 | Web app (nginx serving the SPA, proxying `/api`) |
| http://localhost:3000/admin | Admin panel (sign in with `ADMIN_EMAIL` / `ADMIN_PASSWORD` from `.env`) |
| http://localhost:8080/api | API gateway |
| http://localhost:18888 | Traces / metrics / logs dashboard (Aspire) |
| http://localhost:15672 | RabbitMQ (railbook / railbook_local) |
| http://localhost:8025 | Mailpit inbox (emails sent by the app) |
| localhost:5432 | Postgres (railbook / railbook_local) |

Stop with `docker compose down`; wipe data with `docker compose down -v`.

Each service image has a `migrate` command; compose runs it as a one-shot container before the service starts (catalog also seeds the timetable). Without Razorpay keys in `.env` the app uses the mock provider, so it runs with no accounts at all.

---

## Architecture

```mermaid
flowchart LR
    user([Browser])
    subgraph edge[Edge]
        web[web<br/>nginx + React SPA]
        gw[gateway<br/>YARP · JWT · rate limits · admission]
    end
    subgraph services[Services · .NET 10 minimal APIs]
        identity[identity<br/>accounts, JWT, JWKS, admin users]
        catalog[catalog<br/>stations, trains, search, fares]
        booking[booking<br/>inventory, holds, PNR, cancel]
        worker[booking-worker<br/>expiry, waitlist, charting]
        payment[payment<br/>Razorpay / mock, refunds]
        wr[waitingroom<br/>Tatkal queue]
        notify[notification<br/>emails]
    end
    subgraph data[Data]
        pg[(PostgreSQL<br/>schema per service)]
        vk[(Valkey)]
        mq{{RabbitMQ}}
    end
    rzp[[Razorpay API]]
    smtp[[SMTP / SES]]

    user --> web --> gw
    gw --> identity & catalog & booking & payment & wr
    booking -- quote --> catalog
    payment -- booking lookup --> booking
    identity & catalog & booking & worker & payment --> pg
    wr & gw --> vk
    notify --> vk
    booking & worker & payment <--> mq
    mq --> notify --> smtp
    payment <--> rzp
    user -. Checkout iframe .-> rzp
```

- **One gateway.** The browser only talks to `/api` on its own origin. YARP routes by path, validates JWTs (RS256, keys from identity's JWKS), applies per-user/per-IP token buckets, checks the `admin` role on `/api/admin/*` and demands a waiting-room pass for Tatkal booking.
- **Database per service.** One Postgres server, one schema and one login per service. Nobody reads another service's tables: services call each other over internal HTTP (`/internal/...`, not routed by the gateway) or exchange events.
- **Reliable events.** MassTransit over RabbitMQ with the EF Core transactional outbox and inbox. A state change and the event announcing it commit together, and consumers are idempotent.
- **Stateless pods.** Everything scales horizontally: HPA on CPU, plus KEDA on queue depth and a cron pre-scale for Tatkal openings.

---

## How a booking works

```mermaid
sequenceDiagram
    autonumber
    actor U as User
    participant W as Web (SPA)
    participant G as Gateway
    participant C as Catalog
    participant B as Booking
    participant P as Payment
    participant R as Razorpay
    participant Q as RabbitMQ
    participant N as Notification

    U->>W: Search NDLS → MMCT, date
    W->>G: GET /api/trains/search
    G->>C: route
    C-->>W: trains + fares (in-memory timetable)
    W->>G: GET /api/availability
    G->>B: seats left per class/quota
    U->>W: Passengers → Continue
    W->>G: POST /api/bookings (Idempotency-Key)
    G->>B: (Tatkal: admission pass checked first)
    B->>C: GET /internal/journeys/quote
    B-->>W: PNR, status PENDING_PAYMENT, seats held 10 min
    U->>W: Pay
    W->>G: POST /api/payments {pnr}
    G->>P: route
    P->>B: GET /internal/bookings/{pnr}
    P->>R: POST /v1/orders (amount in paise)
    P-->>W: payment + {keyId, orderId, amount}
    W->>R: Razorpay Checkout (UPI / card / netbanking)
    R-->>W: order_id, payment_id, signature
    W->>G: POST /api/payments/{id}/razorpay/verify
    G->>P: route
    P->>P: HMAC-SHA256(order|payment, key_secret) ✓
    P->>R: GET /v1/payments/{id} (capture if only authorised)
    P->>Q: PaymentSucceeded (outbox)
    Q->>B: confirm booking, allocate berths
    B->>Q: BookingConfirmed (outbox)
    Q->>N: e-ticket email
    W->>G: poll GET /api/bookings/{pnr}
    G-->>W: CONFIRMED · CNF B1/24
```

**Hold expiry.** If payment never arrives, `booking-worker` expires the hold and frees the seats. If a capture lands after the hold expired, booking publishes `BookingPaymentRejected` and payment refunds it automatically.

**Cancellation.** `POST /api/bookings/{pnr}/cancel` applies the cancellation rules (charges by class and time to departure), frees berths, promotes RAC and waitlisted passengers, and publishes `BookingCancelled`. Payment then refunds through Razorpay (`POST /v1/payments/{id}/refund`), once per cancellation.

```mermaid
stateDiagram-v2
    [*] --> PENDING_PAYMENT: POST /api/bookings
    PENDING_PAYMENT --> CONFIRMED: PaymentSucceeded
    PENDING_PAYMENT --> EXPIRED: hold timed out (worker)
    PENDING_PAYMENT --> RELEASED: user releases seats
    CONFIRMED --> CONFIRMED: partial cancel / waitlist promotion
    CONFIRMED --> CANCELLED: every passenger cancelled (refund)
    EXPIRED --> [*]
    RELEASED --> [*]
    CANCELLED --> [*]
```

Passenger statuses: `CNF` (berth), `RAC` (shared side-lower), `WL n` (waitlist), `CAN` and `REL`. Waitlist and RAC move up automatically when seats free up. Charting closes the waitlist before departure and refunds whoever is still on it.

---

## Payments (Razorpay)

`PaymentGateway:Provider` is `auto` by default: Razorpay when `PaymentGateway:Razorpay:KeyId` and `KeySecret` are set, otherwise the in-process **mock** provider (hosted page at `/pay/{orderId}`, signed webhooks). Tests and the k6 Tatkal scenario use the mock.

**Server-side safeguards:**
- The order amount comes from the booking, never from the browser.
- Checkout results count only after the `razorpay_signature` checks out (constant-time comparison) and the payment has been re-read from Razorpay. That re-read must report the same order, and the captured amount must equal the payment.
- Capture is a conditional update, so a retried verify, a webhook and a verify racing each other all settle the payment exactly once.
- Refunds run under a row lock and are keyed (`cancel:{id}`, `rejected:{id}`), so a redelivered event never refunds twice.
- The webhook route `POST /api/payments/razorpay/webhook` checks `X-Razorpay-Signature` against `RAZORPAY_WEBHOOK_SECRET`. It handles `payment.captured`, `payment.failed` and `order.paid`. Set the webhook on the Razorpay dashboard when the app has a public URL; locally the verify call is enough.
- The Content-Security-Policy (nginx and CloudFront) allows only `checkout.razorpay.com` scripts and `api.razorpay.com` frames on top of `'self'`.

**Test mode:** use Razorpay's published test cards (for example `5267 3181 8797 5449`, any future expiry, any CVV, any OTP), or UPI `success@razorpay`. No money moves with `rzp_test_` keys.

---

## Admin panel

`/admin` in the web app, for accounts with the `admin` role. The gateway and each service both enforce the role.

| Section | What it shows / does |
|---|---|
| Overview | Bookings today and all time, confirmed tickets, money collected and refunded, a 14-day bookings chart, a status breakdown, the busiest trains |
| Bookings | Search by PNR, train number, name or email; filter by status; open a booking to see passengers, berths, cancellations and its payments |
| Payments | Every payment attempt with Razorpay order and payment ids, failure reasons and refunds; totals and the live provider |
| Users | Search accounts, make or remove admins (you can't demote yourself), unlock locked-out accounts |
| Trains | The timetable: route, times, running days, stops, distance and classes |

**The first admin** comes from configuration: `Admin:Email` / `Admin:Password` (`ADMIN_EMAIL` / `ADMIN_PASSWORD` in `.env`, or GitHub secrets on AWS). At start-up identity creates that account if it's missing, or promotes it if it exists. After that, admins manage roles from the Users page. A role change applies at the user's next token refresh (at most 15 minutes).

---

## API routes

Everything goes through the gateway at `/api`. **Auth:** `—` public, `user` needs a valid access token, `admin` needs the admin role.

### Identity

| Method | Path | Auth | Purpose |
|---|---|---|---|
| POST | `/api/auth/register` | — | Create account, sign in (rate limited per IP) |
| POST | `/api/auth/login` | — | Sign in; returns access token, sets the httpOnly refresh cookie (lockout after 5 failures) |
| POST | `/api/auth/refresh` | cookie | Rotate the refresh token, new access token (reuse of an old token revokes the family) |
| POST | `/api/auth/logout` | cookie | Revoke the refresh token |
| GET | `/api/me` | user | Current account |
| GET | `/api/admin/users?q=&role=&page=&size=` | admin | Users, with admin count |
| PUT | `/api/admin/users/{id}/role` | admin | `{ "role": "user" \| "admin" }` |
| POST | `/api/admin/users/{id}/unlock` | admin | Clear a login lockout |
| GET | `/.well-known/openid-configuration`, `/.well-known/jwks.json` | internal | Signing keys for the gateway and services |

### Catalog

| Method | Path | Auth | Purpose |
|---|---|---|---|
| GET | `/api/stations?q=&limit=` | — | Station autocomplete |
| GET | `/api/stations/{code}` | — | One station |
| GET | `/api/trains/search?from=&to=&date=&class=` | — | Trains between two stations on a date, with fares |
| GET | `/api/trains/{number}` | — | Train and its full route |
| GET | `/api/admin/trains?q=` | admin | Timetable listing |
| GET | `/api/admin/catalog/summary` | admin | Station and train counts |

### Booking

| Method | Path | Auth | Purpose |
|---|---|---|---|
| GET | `/api/availability?train=&date=&from=&to=&class=` | — | Seats left / RAC / WL per quota |
| GET | `/api/pnr/{pnr}` | — | Public PNR status (no personal details) |
| POST | `/api/bookings` | user | Hold seats; needs an `Idempotency-Key` header, plus a waiting-room pass during Tatkal |
| GET | `/api/bookings` | user | Your bookings |
| GET | `/api/bookings/{pnr}` | user | Full ticket |
| POST | `/api/bookings/{pnr}/release` | user | Give up held seats before paying |
| GET | `/api/bookings/{pnr}/cancellation` | user | Refund quote |
| POST | `/api/bookings/{pnr}/cancel` | user | Cancel some or all passengers |
| GET | `/api/admin/overview` | admin | Dashboard numbers, 14-day series, top trains |
| GET | `/api/admin/bookings?q=&status=&page=&size=` | admin | All bookings |
| GET | `/api/admin/bookings/{pnr}` | admin | Booking with contact, user and payment ids |

### Payment

| Method | Path | Auth | Purpose |
|---|---|---|---|
| POST | `/api/payments` | user | `{ pnr }`: create (or resume) a payment and a Razorpay order |
| GET | `/api/payments/{id}` | user | Payment status |
| POST | `/api/payments/{id}/razorpay/verify` | user | Checkout result `{ razorpayOrderId, razorpayPaymentId, razorpaySignature }` |
| POST | `/api/payments/razorpay/webhook` | signature | Razorpay webhook (not rate limited) |
| POST | `/api/payments/webhook` | signature | Mock provider webhook |
| GET / POST | `/api/mock-gateway/orders/{id}`, `/pay` | — | Mock hosted checkout (only when the mock is active) |
| GET | `/api/admin/payments?q=&status=&page=&size=` | admin | All payments |
| GET | `/api/admin/payments/summary` | admin | Collected, refunded, net, by status, provider |

### Waiting room

| Method | Path | Auth | Purpose |
|---|---|---|---|
| GET | `/api/queue` | — | Is the room open, and how busy |
| POST | `/api/queue/join` | user | Take a place in line |
| GET | `/api/queue/me` | user | Position, ETA, and the admission pass once admitted |

Errors are RFC 9457 problem details (`{ type, title, status, detail, code, errors }`). Every service also exposes `/health/live` and `/health/ready` (not routed publicly).

---

## Frontend routes

React Router, all in `web/src/App.jsx`:

| Path | Page | Access |
|---|---|---|
| `/` | Search (hero, search form, popular routes, booking rules) | public |
| `/trains?from=&to=&date=&class=` | Results with filters, date strip, availability per class | public |
| `/book?train=&date=&from=&to=&class=&quota=` | Passenger details | signed in |
| `/queue` | Tatkal waiting room | signed in |
| `/bookings` | Your bookings | signed in |
| `/bookings/:pnr` | Review and pay (Razorpay Checkout), then the e-ticket and cancellation | signed in |
| `/pnr` | PNR status | public |
| `/sign-in`, `/register`, `/account` | Account | — |
| `/admin` · `/admin/bookings[/:pnr]` · `/admin/payments` · `/admin/users` · `/admin/trains` | Admin panel | admin |
| `/pay/:orderId` | Mock provider's hosted checkout | mock only |

The access token lives only in memory. The refresh token is an httpOnly cookie scoped to `/api/auth`, so a page reload restores the session silently.

---

## Events

```mermaid
flowchart LR
    P[payment] -- PaymentSucceeded --> B[booking]
    B -- BookingConfirmed --> N[notification]
    B -- BookingStatusChanged --> N
    B -- BookingCancelled --> P
    B -- BookingCancelled --> N
    B -- BookingPaymentRejected --> P
    P -- PaymentRefunded --> N
    W[booking-worker] -. expiry, promotion, charting .-> B
```

Every publish goes through the outbox in the same transaction as the state change, and every consumer has an inbox, so redelivery is harmless.

---

## Configuration

Local values come from `compose.yaml` and `.env` (git-ignored; template in `.env.example`).

| Variable (`.env`) | Service setting | Default | Notes |
|---|---|---|---|
| `RAZORPAY_KEY_ID` | `PaymentGateway:Razorpay:KeyId` | empty → mock | `rzp_test_…` or `rzp_live_…` |
| `RAZORPAY_KEY_SECRET` | `PaymentGateway:Razorpay:KeySecret` | empty | Server only, never sent to the browser |
| `RAZORPAY_WEBHOOK_SECRET` | `PaymentGateway:Razorpay:WebhookSecret` | empty | Needed only for dashboard webhooks |
| `CURRENCY` | `PaymentGateway:Razorpay:Currency` | `INR` | |
| `ADMIN_EMAIL` / `ADMIN_PASSWORD` | `Admin:Email` / `Admin:Password` | `admin@railbook.local` / local default | First admin account |
| `RPS_PER_CLIENT`, `BURST_PER_CLIENT` | gateway rate limits | 10 / 20 | Raise for load tests |
| `WAITING_ROOM_ALWAYS_ON` | waiting room | false | Open the Tatkal queue outside the opening windows |

On AWS the same settings come from one Secrets Manager secret (`railbook/<env>/app`), which External Secrets copies into the cluster. Terraform fills it, and the Razorpay and admin values come from optional GitHub repository secrets: `RAZORPAY_KEY_ID`, `RAZORPAY_KEY_SECRET`, `RAZORPAY_WEBHOOK_SECRET`, `ADMIN_EMAIL`, `ADMIN_PASSWORD`.

---

## Build & test

Everything runs in containers:

```powershell
./scripts/dotnet.ps1 build RailBook.slnx
./scripts/dotnet.ps1 test --solution RailBook.slnx
./scripts/npm.ps1 test -- --run
./scripts/npm.ps1 run lint
```

`scripts/dotnet.ps1` runs any `dotnet` command inside the .NET 10 SDK image (cached NuGet volume, Docker access for Testcontainers). `scripts/npm.ps1` runs `npm` in `web/` inside Node 24. Use the `.sh` versions from Git Bash.

Integration tests run each service against real Postgres and Valkey (Testcontainers). Payment tests cover the mock provider and Razorpay, with Razorpay's HTTP API faked at the handler: order creation, signature checks, capture of authorised payments, webhooks, refunds in paise and admin authorisation.

Frontend with hot reload (needs the compose stack for the API):

```powershell
./scripts/npm.ps1 run dev
```

then open http://localhost:5173.

---

## Waiting room

The queue only runs during the Tatkal openings (09:55–10:30 and 10:55–11:30 IST). To try it at any time:

```powershell
$env:WAITING_ROOM_ALWAYS_ON='true'; docker compose up -d waitingroom gateway
```

```mermaid
sequenceDiagram
    actor U as User
    participant G as Gateway
    participant WR as Waiting room
    participant V as Valkey
    U->>G: POST /api/queue/join
    G->>WR: route
    WR->>V: Lua: take the next ticket number (atomic)
    loop every tick
        WR->>V: Lua: admit the next batch in ticket order
    end
    U->>G: GET /api/queue/me (poll)
    G-->>U: position / ETA, then a signed admission pass
    U->>G: POST /api/bookings + pass
    G->>G: verify the signed pass (user, expiry)
```

## Observability and load tests

```powershell
docker compose -f compose.yaml -f deploy/observability/compose.yaml up -d --build
```

Services export OTLP to a collector that feeds Prometheus (metrics, with alert rules in `deploy/observability/alerts.yml`), Loki (logs) and Tempo (traces). Grafana at http://localhost:3001 opens on the **RailBook overview** dashboard.

k6 scenarios live in `loadtest/` (`smoke`, `search`, `tatkal`, `waiting-room`). The Tatkal scenario pays through the mock provider, so run it with `RAZORPAY_KEY_ID=` empty:

```powershell
docker run --rm -v "${PWD}/loadtest:/scripts" --add-host=host.docker.internal:host-gateway -e BASE_URL=http://host.docker.internal:3000 -e VUS=100 grafana/k6 run /scripts/search.js
```

Measured numbers and tuning notes: [docs/performance.md](docs/performance.md).

---

## Kubernetes (kind)

The same images run on a local three-node kind cluster through the Helm chart used on EKS. Only Docker is needed; kind, kubectl and Helm run from a toolbox image (`deploy/tools`).

```powershell
bash deploy/kind/up.sh
```

The app is at http://localhost:8081 and the inbox at http://localhost:8026. Run any tool with `bash scripts/k8s.sh kubectl get pods -n railbook`; remove the cluster with `bash deploy/kind/up.sh --down`.

## AWS

```mermaid
flowchart TB
    gh[GitHub Actions<br/>OIDC, no stored AWS keys] -->|Power: start / stop| tf[Terraform]
    gh -->|build, scan, sign| ecr[(ECR)]
    subgraph aws[AWS · ap-south-1]
        cf[CloudFront + WAF<br/>when cdn_enabled] --> alb[ALB]
        s3[(S3 · SPA)] --- cf
        alb --> eks
        subgraph eks[EKS · Spot nodes]
            pods[web · gateway · services<br/>HPA + KEDA]
        end
        pods --> rds[(RDS PostgreSQL)]
        pods --> ec[(ElastiCache Valkey)]
        pods --> amq{{Amazon MQ RabbitMQ}}
        sm[Secrets Manager] -->|External Secrets| pods
    end
    tf --> aws
    ecr --> pods
```

Terraform for dev and prod is in [deploy/terraform](deploy/terraform/README.md), with setup steps and costs.

**One-click start / stop:** GitHub → Actions → **Power (dev on AWS)** → Run workflow → `start` (about 20 minutes; the app URL is in the run summary) or `stop` (destroys everything except images and Terraform state, so idle cost is about $0). Until AWS verifies the account for CloudFront, dev runs with `cdn_enabled = false`: a public ALB serves the web pods directly over HTTP.

**HTTPS without a domain:** while CloudFront is off, `start` also runs a [Cloudflare quick tunnel](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/do-more-with-tunnels/trycloudflare/) (`tunnel.enabled`, [tunnel.yaml](deploy/helm/railbook/templates/tunnel.yaml)). A cloudflared pod dials out through the NAT and serves the web service at a random `https://*.trycloudflare.com` address, which the run summary prints as **App (HTTPS)**. It is free and needs no domain or certificate, but the address changes on every start. For a fixed HTTPS URL, ask AWS Support to enable CloudFront on the account, then set `cdn_enabled = true` in `envs/dev` (CloudFront serves its default certificate on `*.cloudfront.net`).

---

## Repository layout

```
src/BuildingBlocks   shared: telemetry, health, errors, EF Core setup, JWT auth + admin policy, migrate command
src/Gateway          YARP gateway: routing, token and role checks, per-user/IP rate limiting, admission passes
src/Identity         register, login, rotating refresh tokens, JWKS, admin users + first-admin bootstrap
src/Catalog          stations, trains, timetable search, fares, admin timetable views
src/Booking          seat inventory (segment-aware), holds, PNR, availability, RAC/waitlist, cancellation, admin views
src/Booking.Worker   hold expiry, waitlist promotion, chart preparation
src/Payment          Razorpay (orders, checkout verify, webhooks, refunds), mock provider, admin views
src/WaitingRoom      Tatkal waiting room: FIFO tickets in Valkey, admission passes
src/Notification     ticket, status-change, cancellation and refund emails (RabbitMQ consumer, SMTP)
src/Messaging        event contracts + MassTransit/RabbitMQ setup with the EF Core outbox/inbox
web/                 React (JavaScript) + Vite SPA, served by nginx; admin panel in web/src/pages/admin
tests/               xUnit v3 tests; integration tests use Testcontainers (Postgres, Valkey)
loadtest/            k6 load tests (smoke, search, tatkal, waiting-room)
deploy/helm          railbook chart (all services) + railbook-infra (local Postgres/Valkey/RabbitMQ/Mailpit)
deploy/kind          local cluster config and bring-up script
deploy/terraform     AWS: bootstrap, per-environment module, dev/prod roots
deploy/observability Prometheus, Loki, Tempo, Grafana overlay
.github/workflows    CI, quality, security, image builds, deploys, Power (start/stop dev)
```

## Mobile app (Android)

`mobile/` is a React Native app built with Expo (plain JavaScript). It has no backend of its own: it calls the same `/api` routes as the website, against the server set under **Account → Server** (default: `expo.extra.apiUrl` in `mobile/app.json`). Screens: search with station picker, results, live availability per quota, passenger details, Tatkal waiting room, booking with hold countdown, Razorpay checkout (in a WebView, verified by the API), passenger cancellation with refund quote, my bookings, PNR status, sign in / register.

**Get the APK:** pushes to `mobile/**` run **Mobile APK** (`.github/workflows/mobile.yml`). It runs `expo prebuild` and Gradle `assembleRelease` on the runner and publishes `RailBook.apk` as a GitHub release (`mobile-v1.0.N`). Run it by hand with `api_url` to bake in a new default server. The APK is signed with the template debug key, which is fine for sideloading but not for the Play Store.

Local bundle check without an Android SDK: `./scripts/mobile.sh npx expo export --platform android`.

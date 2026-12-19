# RailBook API reference

This is for developers who want to call the RailBook backend directly or build another client. The website and the Android app both use only these endpoints.

- [Basics](#basics)
- [Authentication](#authentication)
- [Errors](#errors)
- [Rate limits](#rate-limits)
- [Endpoints](#endpoints): [Auth](#auth) · [Stations and trains](#stations-and-trains) · [Availability and PNR](#availability-and-pnr) · [Bookings](#bookings) · [Waiting room](#waiting-room) · [Payments](#payments) · [Admin](#admin)
- [End-to-end booking flow](#end-to-end-booking-flow)
- [Reference values](#reference-values)

## Basics

| Item | Value |
| --- | --- |
| Base URL (local, `docker compose up`) | `http://localhost:8080` (gateway). The website at `http://localhost:3000` forwards `/api` to the gateway. |
| Base URL (AWS demo) | The **App (HTTPS)** link in the latest *Power (dev on AWS)* run, for example `https://<words>.trycloudflare.com` |
| Format | JSON in and out, `Content-Type: application/json`, property names in **camelCase** |
| Dates | Journey dates are `YYYY-MM-DD`. Timestamps are ISO 8601 with offset (UTC). Train departure/arrival times are local Indian time without offset. |
| Money | Rupees as decimal numbers (`1245.00`). Razorpay amounts are in paise (integer). |
| Health | `GET /api` returns `{ "service": "railbook-gateway", "status": "ok" }` |

All requests go through the **gateway** (YARP). It checks JWTs, applies rate limits and the waiting room, then forwards to one of the services:

| Path prefix | Service |
| --- | --- |
| `/api/auth/*`, `/api/me`, `/api/admin/users/*` | Identity |
| `/api/stations/*`, `/api/trains/*`, `/api/admin/trains`, `/api/admin/catalog/*` | Catalog |
| `/api/availability`, `/api/pnr/*`, `/api/bookings/*`, `/api/admin/overview`, `/api/admin/bookings/*` | Booking |
| `/api/payments/*`, `/api/mock-gateway/*`, `/api/admin/payments/*` | Payment |
| `/api/queue/*` | Waiting room |

Paths starting with `/internal/` are service-to-service only and are not exposed by the gateway.

## Authentication

RailBook uses short-lived **access tokens** (JWT, RS256) plus a **refresh token** in a cookie.

| Token | Where it lives | Lifetime |
| --- | --- | --- |
| Access token | Response body (`accessToken`). Send it as `Authorization: Bearer <token>`. | 15 minutes |
| Refresh token | Cookie `rb_refresh`: `HttpOnly`, `SameSite=Strict`, path `/api/auth`, `Secure` over HTTPS | 14 days; rotated on every refresh |

Typical client logic:

1. `POST /api/auth/login` (or `register`) and keep `accessToken` in memory.
2. Call APIs with `Authorization: Bearer <accessToken>`.
3. On a `401`, call `POST /api/auth/refresh` once (the cookie is sent automatically), then retry the request with the new token.
4. On app start, call `POST /api/auth/refresh`: `200` means the user is still signed in, `204` means nobody is.

The token carries the user id (`sub`), email, name and `role` (`user` or `admin`). A role change takes effect on the next refresh. Public signing keys are at `/.well-known/jwks.json` on the Identity service (OpenID discovery at `/.well-known/openid-configuration`).

**Auth column in the tables below:** `—` public · `User` any signed-in user · `Admin` role `admin` only.

## Errors

Every error is an [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) problem response with a stable `code` you can switch on:

```json
{
  "type": "https://railbook.dev/errors/hold_expired",
  "title": "Conflict",
  "status": 409,
  "detail": "The seat hold expired. Book again.",
  "code": "hold_expired"
}
```

Validation failures (`400`) also include `errors`, keyed by field name, with messages written for end users.

| Status | Meaning |
| --- | --- |
| 400 | Invalid input (`code` such as `missing_parameters`, `invalid_pnr`, `unknown_class`) |
| 401 | Missing/expired token, or wrong credentials (`invalid_credentials`, `session_expired`) |
| 403 | Not allowed: not an admin, or no waiting-room pass (`admission_required`) |
| 404 | Not found (`train_not_found`, `station_not_found`, `user_not_found`, …) |
| 409 | Conflict with current state (`email_taken`, `mobile_taken`, `self_demotion`, …) |
| 423 | Account locked after 5 wrong passwords (`account_locked`, 15 minutes) |
| 429 | Rate limited; wait for the number of seconds in `Retry-After` |

## Rate limits

| Scope | Limit |
| --- | --- |
| Every client (user id, or IP if anonymous) | 10 requests/second, bursts up to 20 |
| `POST /api/auth/login`, `POST /api/auth/register` | 20 per minute per IP |
| `POST /api/bookings` | 6 per minute per user |
| `POST /api/queue/join` | 10 per minute per user |

Payment webhooks are not rate limited.

## Endpoints

### Auth

| Method | Path | Auth | Purpose |
| --- | --- | --- | --- |
| POST | `/api/auth/register` | — | Create an account and sign in |
| POST | `/api/auth/login` | — | Sign in |
| POST | `/api/auth/refresh` | cookie | New access token; rotates the refresh cookie |
| POST | `/api/auth/logout` | cookie | Revoke the refresh token and clear the cookie |
| GET | `/api/me` | User | The signed-in user |

**Register.** Returns `201`.

```json
{
  "fullName": "Asha Verma",
  "email": "asha@example.com",
  "mobile": "9876543210",
  "password": "Travel2026"
}
```

- `fullName`: 2–100 characters.
- `mobile`: a 10-digit Indian number starting with 6–9. It must be unique.
- `password`: 8–128 characters, with at least one letter and one digit.

**Login.** Send `{ "email": "...", "password": "..." }`. Login, register and refresh all return:

```json
{
  "accessToken": "eyJhbGciOiJSUzI1NiIs...",
  "expiresAt": "2026-12-19T10:15:00+00:00",
  "user": { "id": "0b6f…", "fullName": "Asha Verma", "email": "asha@example.com", "mobile": "9876543210", "role": "user" }
}
```

`refresh` returns `204` (no body) when there is no cookie.

### Stations and trains

| Method | Path | Auth | Purpose |
| --- | --- | --- | --- |
| GET | `/api/stations?q=pune&limit=8` | — | Autocomplete by code, name or city. `limit` 1–25, default 8. |
| GET | `/api/stations/{code}` | — | One station |
| GET | `/api/trains/search?from=PUNE&to=CSMT&date=2026-12-24&class=3A` | — | Trains between two stations on a date. `class` is optional. |
| GET | `/api/trains/{number}` | — | Train details: running days, classes, every stop |

Station: `{ "code": "PUNE", "name": "Pune Jn", "city": "Pune" }`

Search response:

```json
{
  "from": { "code": "PUNE", "name": "Pune Jn", "city": "Pune" },
  "to":   { "code": "CSMT", "name": "Mumbai CSMT", "city": "Mumbai" },
  "date": "2026-12-24",
  "trains": [
    {
      "number": "12124", "name": "Deccan Queen", "type": "Superfast",
      "runDays": ["Mon","Tue","Wed","Thu","Fri","Sat","Sun"],
      "from": { "code": "PUNE", "name": "Pune Jn", "city": "Pune" },
      "to":   { "code": "CSMT", "name": "Mumbai CSMT", "city": "Mumbai" },
      "departure": "2026-12-24T07:15:00", "arrival": "2026-12-24T10:25:00",
      "durationMinutes": 190, "distanceKm": 192,
      "classes": [ { "code": "CC", "name": "AC Chair Car", "fare": 455.00 } ]
    }
  ]
}
```

The date must fall inside the advance reservation period; otherwise the response is a `400`. Train details return `{ number, name, type, runDays, classes, stops: [{ seq, station, arrival, departure, day, distanceKm, haltMinutes }] }`.

### Availability and PNR

| Method | Path | Auth | Purpose |
| --- | --- | --- | --- |
| GET | `/api/availability?train=12124&date=2026-12-24&from=PUNE&to=CSMT&class=CC` | — | Live seats per quota. All five parameters are required. |
| GET | `/api/pnr/{pnr}` | — | Public PNR status. Passenger names, ages and the fare are left out. |

Availability returns the train, class and stations plus:

```json
"quotas": [
  { "code": "GN", "name": "General", "available": 42, "fare": 455.00, "open": true,  "opensAt": null, "status": "AVAILABLE", "rac": 0, "waitlist": 0 },
  { "code": "TQ", "name": "Tatkal",  "available": 0,  "fare": 0,      "open": false, "opensAt": "2026-12-23T04:30:00+00:00", "status": "WL", "rac": 0, "waitlist": 0 }
]
```

`status` is `AVAILABLE`, `RAC`, `WL` (a booking now would be waitlisted) or `REGRET` (waiting list full).

### Bookings

All booking endpoints need `User` and only see the caller's own bookings.

| Method | Path | Purpose |
| --- | --- | --- |
| POST | `/api/bookings` | Hold seats and create a PNR (needs the `Idempotency-Key` header) |
| GET | `/api/bookings` | The user's bookings, newest first |
| GET | `/api/bookings/{pnr}` | One booking |
| POST | `/api/bookings/{pnr}/release` | Give up an unpaid hold now |
| GET | `/api/bookings/{pnr}/cancellation?passengers=1&passengers=2` | Quote the charge and refund before cancelling |
| POST | `/api/bookings/{pnr}/cancel` | Cancel some or all passengers |

**Create a booking.** Required headers:

- `Idempotency-Key`: 8–64 letters, digits or dashes; use a new UUID for each attempt.
- `X-Admission-Pass`: only while a waiting-room window is open; see [Waiting room](#waiting-room).

Body:

```json
{
  "train": "12124",
  "date": "2026-12-24",
  "from": "PUNE",
  "to": "CSMT",
  "class": "CC",
  "quota": "GN",
  "onlyIfConfirmed": false,
  "passengers": [
    { "name": "Asha Verma", "age": 31, "gender": "F", "berthPreference": "WS" }
  ]
}
```

| Field | Rule |
| --- | --- |
| `train` | 5 digits |
| `class` | `1A 2A 3A 3E SL CC EC 2S` |
| `quota` | `GN` (default), `TQ` Tatkal, `LD` Ladies, `SS` Senior citizen |
| `passengers` | 1–6 (Tatkal: up to 4). `name` 2–50 letters, `age` 5–125, `gender` `M`/`F`/`T` |
| `berthPreference` | Optional: `LB MB UB SL SU WS MS AS` |
| `onlyIfConfirmed` | `true` refuses the booking unless every passenger gets a confirmed berth |

The response is `201` with the booking. Retrying with the same key returns the original booking with `200` and the header `Idempotent-Replayed: true`. Confirmed berths are held for **10 minutes** (`holdExpiresAt`) until payment.

**Booking object:**

```json
{
  "pnr": "4821936057",
  "status": "PENDING_PAYMENT",
  "trainNumber": "12124", "trainName": "Deccan Queen",
  "journeyDate": "2026-12-24",
  "from": { "code": "PUNE", "name": "Pune Jn" }, "to": { "code": "CSMT", "name": "Mumbai CSMT" },
  "departure": "2026-12-24T07:15:00", "arrival": "2026-12-24T10:25:00", "distanceKm": 192,
  "class": "CC", "quota": "GN",
  "passengers": [
    { "number": 1, "name": "Asha Verma", "age": 31, "gender": "F",
      "status": "HELD", "position": null, "bookedStatus": "CNF", "bookedPosition": null,
      "coach": "C3", "seat": 14, "berth": "WS", "berthName": "Window side" }
  ],
  "fare": { "baseFare": 455.00, "tatkalCharge": 0, "passengers": 1, "total": 455.00 },
  "holdExpiresAt": "2026-12-19T10:10:00+00:00",
  "bookedAt": "2026-12-19T10:00:00+00:00",
  "refundedAmount": 0,
  "cancellations": []
}
```

- `status` (booking): `PENDING_PAYMENT`, `CONFIRMED`, `EXPIRED`, `RELEASED`, `CANCELLED`.
- `passengers[].status` (now): `HELD` (unpaid), `CNF`, `RAC`, `WL`, `CAN`, `REL`. `position` is the RAC or WL number.
- `bookedStatus` is what was printed on the ticket at booking time.
- `coach`, `seat` and `berth` are only set for `CNF` and `RAC`.

**Cancel.** The body `{ "passengers": [2] }` cancels passenger 2. An empty body or empty list cancels everyone still travelling. The quote endpoint returns:

```json
{ "pnr": "4821936057", "fare": 455.00, "charge": 90.00, "refund": 365.00,
  "passengers": [ { "number": 1, "status": "CNF", "fare": 455.00, "charge": 90.00, "refund": 365.00 } ] }
```

The refund goes back through the payment provider automatically, and waitlisted passengers move up.

### Waiting room

Around Tatkal opening time, booking creation is protected by a virtual queue so a traffic spike can't overload inventory.

| Method | Path | Auth | Purpose |
| --- | --- | --- | --- |
| GET | `/api/queue` | — | Is a window active now? `{ active, window, opensAt, closesAt, nextOpensAt, admitPerSecond }` |
| POST | `/api/queue/join` | User | Take a ticket in the current window |
| GET | `/api/queue/me` | User | Your place in the queue |

Queue response:

```json
{ "status": "WAITING", "window": "tatkal-ac", "ticket": 1834, "ahead": 412, "joined": 2100,
  "etaSeconds": 21, "pollAfterSeconds": 2, "pass": null, "passExpiresAt": null }
```

`status` is one of:

- `NOT_REQUIRED`: no window is active, so book normally.
- `NOT_JOINED`
- `WAITING`: poll `/api/queue/me` again after `pollAfterSeconds`.
- `ADMITTED`: `pass` holds the admission pass. Send it as `X-Admission-Pass` on `POST /api/bookings` before `passExpiresAt`.

The pass is HMAC-signed and bound to the user and the window. Without it, booking returns `403 admission_required`.

### Payments

| Method | Path | Auth | Purpose |
| --- | --- | --- | --- |
| POST | `/api/payments` | User | Start (or resume) payment for a PNR: `{ "pnr": "4821936057" }` |
| GET | `/api/payments/{id}` | User | Payment status |
| POST | `/api/payments/{id}/razorpay/verify` | User | Send the Razorpay Checkout result to the server for verification |
| POST | `/api/payments/razorpay/webhook` | signature | Razorpay webhook (`payment.captured`, `payment.failed`, `order.paid`) |
| POST | `/api/payments/webhook` | signature | Mock-gateway webhook |
| GET | `/api/mock-gateway/orders/{orderId}` | — | Test-payment page data (only when Razorpay is off) |
| POST | `/api/mock-gateway/orders/{orderId}/pay` | — | Simulate success or failure on the test page |

Payment object:

```json
{
  "id": "6d2c…", "pnr": "4821936057", "amount": 455.00, "refundedAmount": 0, "currency": "INR",
  "status": "CREATED", "provider": "razorpay",
  "checkoutUrl": null,
  "razorpay": { "keyId": "rzp_test_…", "orderId": "order_P…", "amount": 45500, "currency": "INR", "name": "Asha Verma", "email": "asha@example.com" },
  "failureReason": null, "createdAt": "…", "paidAt": null, "refundedAt": null
}
```

- `status`: `CREATED`, `SUCCEEDED`, `FAILED`, `PARTIALLY_REFUNDED`, `REFUNDED`.
- With **Razorpay**, open Razorpay Checkout using the `razorpay` block. Its success handler gives you `razorpay_order_id`, `razorpay_payment_id` and `razorpay_signature`. Post them as `{ "razorpayOrderId", "razorpayPaymentId", "razorpaySignature" }` to `/verify`. The server checks the signature before it trusts anything.
- With the **mock gateway**, redirect the user to `checkoutUrl`.
- Either way the booking turns `CONFIRMED` asynchronously (RabbitMQ event), usually within a second or two. Poll `GET /api/bookings/{pnr}`.

### Admin

All of these need `Admin`. The bookings, payments and users lists take `page` (from 1) and `size` (1–100, default 25), and return `{ total, items }`.

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/admin/overview` | Totals, today's numbers, 14-day series, bookings by status, passenger status counts, top trains |
| GET | `/api/admin/bookings?status=CONFIRMED&q=12124` | All bookings; `q` matches PNR, train number, contact name or email |
| GET | `/api/admin/bookings/{pnr}` | Any booking, with passengers and cancellations |
| GET | `/api/admin/payments?status=SUCCEEDED&q=` | All payments and refunds; `q` matches PNR, order id, transaction id or email |
| GET | `/api/admin/payments/summary` | `{ provider, collected, refunded, net, byStatus }` |
| GET | `/api/admin/users?q=&role=admin` | All users, plus an `admins` count |
| PUT | `/api/admin/users/{id}/role` | `{ "role": "admin" }` or `{ "role": "user" }`. You can't demote yourself. |
| POST | `/api/admin/users/{id}/unlock` | Clear a lockout (`204`) |
| GET | `/api/admin/trains?q=` | Timetable: trains, routes, classes |
| GET | `/api/admin/catalog/summary` | Station and train counts, trains by type |

## End-to-end booking flow

```mermaid
sequenceDiagram
  participant C as Client
  participant G as Gateway
  participant B as Booking
  participant P as Payment
  participant R as Razorpay
  C->>G: GET /api/trains/search
  C->>G: GET /api/availability
  C->>G: GET /api/queue (Tatkal window? join and poll until ADMITTED)
  C->>G: POST /api/bookings + Idempotency-Key [+ X-Admission-Pass]
  G->>B: create, hold berths for 10 min
  C->>G: POST /api/payments {pnr}
  G->>P: create Razorpay order
  C->>R: Checkout (UPI / card)
  C->>G: POST /api/payments/{id}/razorpay/verify
  P-->>B: PaymentSucceeded (RabbitMQ)
  C->>G: GET /api/bookings/{pnr} until status = CONFIRMED
```

The same flow with `curl` against a local stack:

```bash
API=http://localhost:8080
TOKEN=$(curl -s -c jar -H 'Content-Type: application/json' \
  -d '{"email":"traveller@railbook.demo","password":"Demo@2026"}' $API/api/auth/login | jq -r .accessToken)

curl -s "$API/api/trains/search?from=PUNE&to=CSMT&date=2026-12-24" | jq '.trains[0]'

PNR=$(curl -s -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $(uuidgen)" \
  -d '{"train":"12124","date":"2026-12-24","from":"PUNE","to":"CSMT","class":"CC",
       "passengers":[{"name":"Asha Verma","age":31,"gender":"F"}]}' \
  $API/api/bookings | jq -r .pnr)

curl -s -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d "{\"pnr\":\"$PNR\"}" $API/api/payments | jq
```

Use a train, stations and date from your own search results. The values above are only examples.

## Reference values

| Code | Class | | Code | Quota |
| --- | --- | --- | --- | --- |
| `1A` | AC First Class | | `GN` | General |
| `2A` | AC 2 Tier | | `TQ` | Tatkal (opens 1 day before: 10:00 AC, 11:00 non-AC, IST) |
| `3A` | AC 3 Tier | | `LD` | Ladies |
| `3E` | AC 3 Economy | | `SS` | Senior citizen |
| `SL` | Sleeper | | | |
| `CC` | AC Chair Car | | | |
| `EC` | Executive Chair Car | | | |
| `2S` | Second Sitting | | | |

Berth preferences: `LB` lower, `MB` middle, `UB` upper, `SL` side lower, `SU` side upper, `WS` window seat, `MS` middle seat, `AS` aisle seat.

Demo accounts for testing (password `Demo@2026`, enabled in local and dev only): `admin@railbook.demo` (admin), `traveller@railbook.demo`, `family@railbook.demo`, `tester@railbook.demo`.

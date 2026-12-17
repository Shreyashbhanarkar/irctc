# Performance and tuning

## Local baseline (Docker Compose, one laptop)

Measured on 2026-12-17 with the full stack plus the observability overlay on Docker Desktop (WSL2). Each service ran as one replica, with Postgres, Valkey and RabbitMQ in single containers. k6 ran on the same machine, so these numbers show the shape of the system, not its capacity. The EKS run is listed under "On AWS" below.

Load tests come from one IP, so the run raises the gateway's per-client limits with `AUTH_PER_MINUTE_PER_IP`, `RPS_PER_CLIENT` and `BURST_PER_CLIENT`. It also sets `WAITING_ROOM_ALWAYS_ON=true` so the queue is open.

| Scenario | Load | Result |
|---|---|---|
| `smoke` | 5 VUs, 20 s | 0 failures, p95 29 ms |
| `search` | 300 VUs, 2 min (station, train search, availability) | 214 req/s, 36k requests, 0 failures. Search p95 6 ms, availability p95 12 ms |
| `tatkal` | 200 users at once: queue, admission, book, pay | 200/200 booked and paid, 0 errors. Admission wait p95 4.8 s at 50/s. Booking p95 2.3 s. Full journey p95 18.6 s |
| `waiting-room` (phase 6) | 300 VUs | 0 failures, 0 out of FIFO order, `queue/me` p95 123 ms |

## What the numbers say

- **Reads are cheap.** Search and availability are served from in-memory timetable snapshots and Valkey, so latency stays in single-digit milliseconds. Throughput is bound by the k6 host, not the services.
- **Booking is the hot spot, by design.** All 200 Tatkal users booked the same train and class, so their requests wait on that journey's queue lock (one transaction at a time per journey/class, which is what keeps seat allocation exact). Booking p95 grows with the number of people admitted per second. The waiting room's `AdmitPerSecond` is the control knob: it should stay below what one journey/class can commit per second, which here is about 50 bookings/s per queue.
- **Bug found and fixed.** Mock-gateway webhooks all arrive from the payment service's one IP. The gateway's per-client token bucket throttled them under load, which opened the payment service's retry circuit breaker and failed 78 of 200 payments. Webhooks are signed, so they are now exempt from the per-client bucket. On rerun all 200 payments went through.

## Tuning knobs

| Knob | Where | Default | Effect |
|---|---|---|---|
| `WaitingRoom:AdmitPerSecond` | waiting room + gateway | 50 | Admission rate into booking; keep under per-journey commit rate |
| `RateLimiting:*` | gateway | 10 rps / 20 burst per client; 6 bookings/min/user | Abuse protection; raise only for load tests |
| HPA / KEDA | `deploy/helm/railbook/values*.yaml` | CPU 70%; cron prescale 09:45–11:30 IST | Booking and gateway pods are already scaled out before the Tatkal opening |
| Postgres pool | connection strings (`Maximum Pool Size`) | Npgsql default 100 | Pods × pool must stay under RDS `max_connections` |

## Watching it

Grafana's **RailBook overview** dashboard shows these during a run:

- request rate, 5xx ratio and p95 per service
- bookings by quota and seat status, and how holds end
- waiting-room depth and admission rate
- payments, emails, RabbitMQ queues
- recent warnings and errors

Alert rules are in `deploy/observability/alerts.yml`.

## On AWS (to run after the dev environment is up)

```
gh workflow run loadtest.yml -f scenario=tatkal -f vus=2000
```

One GitHub runner manages a few thousand VUs. For the 50k-user Tatkal simulation, run the same script with the k6 operator inside the cluster and record the RPS, p95 and pod counts here.

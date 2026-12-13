#!/usr/bin/env bash
# Post-deploy smoke test: read-only calls through the public entry point that
# touch every request path a user needs (SPA, gateway, catalog + Postgres,
# booking, waiting room + Valkey, identity). Usage: smoke.sh https://app.example
set -euo pipefail

base="${1:?usage: smoke.sh <base-url>}"
base="${base%/}"
fail=0

check() {
  local name="$1" path="$2" expect="$3" body status
  body="$(mktemp)"
  for attempt in 1 2 3 4 5; do
    status="$(curl -sS -o "$body" -w '%{http_code}' --max-time 10 "$base$path" || echo 000)"
    if [[ "$status" == "$expect" ]]; then
      echo "ok   $name ($status)"
      rm -f "$body"
      return
    fi
    sleep $((attempt * 2))
  done
  echo "FAIL $name: $path returned $status, expected $expect"
  head -c 300 "$body"; echo
  rm -f "$body"
  fail=1
}

# Two days out: inside the booking window whatever the runner's time zone.
date="$(date -u -d '+2 days' +%F)"
check "web app"          "/"                                             200
check "gateway"          "/api/"                                         200
check "station search"   "/api/stations?q=pune"                          200
check "train search"     "/api/trains/search?from=NDLS&to=MMCT&date=$date" 200
check "pnr lookup"       "/api/pnr/0000000000"                           404
check "waiting room"     "/api/queue"                                    200
check "session restore"  "/api/auth/refresh"                             405
check "auth required"    "/api/bookings"                                 401

exit "$fail"

// Tatkal-opening load test for the waiting room.
//
// Every virtual user is a signed-in account that joins the queue, polls its
// position at the rate the server asks for, and records how long admission took.
// Pass criteria: no 5xx, no failed requests, every VU admitted, and admission in
// ticket order (checked from the server's own ticket/position numbers).
//
//   docker run --rm -i --network host -e BASE_URL=http://localhost:3000 -e VUS=200 \
//     grafana/k6 run - < tests/load/waiting-room.js
//
// Start the stack with WAITING_ROOM_ALWAYS_ON=true (and AUTH_PER_MINUTE_PER_IP
// high enough for setup) so the room is open outside the real Tatkal windows.
import http from 'k6/http'
import { check, sleep } from 'k6'
import { Counter, Trend } from 'k6/metrics'
import exec from 'k6/execution'

const BASE = __ENV.BASE_URL || 'http://localhost:3000'
const VUS = Number(__ENV.VUS || 200)
const MAX_WAIT_SECONDS = Number(__ENV.MAX_WAIT_SECONDS || 600)

const admitWait = new Trend('queue_admit_wait', true)
const outOfOrder = new Counter('queue_out_of_order')
const notAdmitted = new Counter('queue_not_admitted')
const serverErrors = new Counter('server_errors')

export const options = {
  setupTimeout: '20m',
  scenarios: {
    opening: {
      executor: 'per-vu-iterations',
      vus: VUS,
      iterations: 1,
      maxDuration: `${MAX_WAIT_SECONDS + 120}s`,
    },
  },
  thresholds: {
    server_errors: ['count==0'],
    queue_not_admitted: ['count==0'],
    queue_out_of_order: ['count==0'],
    http_req_failed: ['rate<0.01'],
    'http_req_duration{name:queue-me}': ['p(95)<250'],
  },
}

const json = { headers: { 'Content-Type': 'application/json' } }

function request(method, path, body, token, name) {
  const params = { headers: { 'Content-Type': 'application/json' }, tags: { name } }
  if (token) params.headers.Authorization = `Bearer ${token}`
  for (let attempt = 0; attempt < 30; attempt++) {
    const res = http.request(method, `${BASE}${path}`, body ? JSON.stringify(body) : null, params)
    if (res.status >= 500) serverErrors.add(1)
    if (res.status !== 429) return res
    sleep(Number(res.headers['Retry-After'] || 1))
  }
  throw new Error(`${name}: still rate limited`)
}

// One account per VU (one queue place per account is the rule being tested).
export function setup() {
  const room = http.get(`${BASE}/api/queue`, json).json()
  if (!room.active) throw new Error('The waiting room is closed. Start the stack with WAITING_ROOM_ALWAYS_ON=true.')
  const tokens = []
  for (let i = 0; i < VUS; i++) {
    const res = request('POST', '/api/auth/register', {
      fullName: 'Load Test',
      email: `load-${Date.now()}-${i}-${Math.floor(Math.random() * 1e6)}@example.com`,
      mobile: `9${String(Math.floor(Math.random() * 1e9)).padStart(9, '0')}`,
      password: `Lt-${Math.random().toString(36).slice(2)}9a`,
    }, null, 'register')
    check(res, { registered: (r) => r.status === 201 })
    tokens.push(res.json('accessToken'))
  }
  return { tokens }
}

export default function ({ tokens }) {
  const token = tokens[exec.vu.idInTest - 1]
  const started = Date.now()

  const joined = request('POST', '/api/queue/join', null, token, 'queue-join')
  check(joined, { joined: (r) => r.status === 200 })
  let state = joined.json()
  const ticket = state.ticket

  while (state.status === 'WAITING' && (Date.now() - started) / 1000 < MAX_WAIT_SECONDS) {
    sleep(state.pollAfterSeconds)
    const res = request('GET', '/api/queue/me', null, token, 'queue-me')
    check(res, { polled: (r) => r.status === 200 })
    const next = res.json()
    // FIFO: people ahead must never grow, and the ticket never changes.
    if (next.ticket !== ticket || (next.status === 'WAITING' && next.ahead > state.ahead)) outOfOrder.add(1)
    state = next
  }

  if (state.status === 'ADMITTED' || state.status === 'NOT_REQUIRED') {
    admitWait.add(Date.now() - started)
    check(state, { 'pass issued': (s) => s.status === 'NOT_REQUIRED' || Boolean(s.pass) })
  } else {
    notAdmitted.add(1)
  }
}

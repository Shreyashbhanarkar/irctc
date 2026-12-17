// Opening rush, end to end: every VU is a signed-in user who joins the waiting
// room, waits for admission, books with the pass, and pays via the mock gateway.
// Run with the room open (WAITING_ROOM_ALWAYS_ON=true locally). General quota is
// used so the script runs at any time of day; Tatkal only differs in opening time.
import { check, sleep } from 'k6'
import { Counter, Trend } from 'k6/metrics'
import exec from 'k6/execution'
import { call, register, trainsOf, travelDate, VUS } from './lib.js'

const admitWait = new Trend('queue_admit_wait', true)
const journey = new Trend('journey_duration', true)
const booked = new Counter('bookings_made')
const paid = new Counter('bookings_paid')
const soldOut = new Counter('bookings_regret')

export const options = {
  setupTimeout: '20m',
  scenarios: { opening: { executor: 'per-vu-iterations', vus: VUS, iterations: 1, maxDuration: '15m' } },
  thresholds: {
    server_errors: ['count==0'],
    http_req_failed: ['rate<0.02'],
    'http_req_duration{name:book}': ['p(95)<3000'],
    'http_req_duration{name:queue-me}': ['p(95)<250'],
  },
}

export function setup() {
  const date = travelDate(5)
  const res = call('GET', `/api/trains/search?from=NDLS&to=MMCT&date=${date}`, null, { name: 'search' })
  const train = trainsOf(res).find((t) => t.classes.some((c) => c.code === '3A')) || trainsOf(res)[0]
  if (!train) throw new Error('No train found for the scenario')
  const cls = train.classes.some((c) => c.code === '3A') ? '3A' : train.classes[0].code
  const tokens = []
  for (let i = 0; i < VUS; i++) tokens.push(register(i))
  return { tokens, trip: { train: train.number, date, from: 'NDLS', to: 'MMCT', class: cls } }
}

export default function ({ tokens, trip }) {
  const token = tokens[exec.vu.idInTest - 1]
  const started = Date.now()

  let state = call('POST', '/api/queue/join', null, { token, name: 'queue-join' }).json()
  while (state.status === 'WAITING') {
    sleep(state.pollAfterSeconds || 2)
    state = call('GET', '/api/queue/me', null, { token, name: 'queue-me' }).json()
  }
  admitWait.add(Date.now() - started)
  const headers = state.pass ? { 'X-Admission-Pass': state.pass } : {}

  const res = call('POST', '/api/bookings', {
    ...trip, quota: 'GN', onlyIfConfirmed: false,
    passengers: [{ name: 'Load Test', age: 30 + (exec.vu.idInTest % 30), gender: exec.vu.idInTest % 2 ? 'M' : 'F', berthPreference: null }],
  }, { token, headers: { ...headers, 'Idempotency-Key': `k6-${exec.vu.idInTest}-${started}` }, name: 'book' })
  if (res.status === 409) { soldOut.add(1); return }
  if (!check(res, { booked: (r) => r.status === 201 || r.status === 200 })) return
  booked.add(1)

  const payment = call('POST', '/api/payments', { pnr: res.json('pnr') }, { token, name: 'pay-start' })
  if (!check(payment, { 'payment started': (r) => r.status === 201 || r.status === 200 })) return
  const orderId = payment.json('checkoutUrl').split('/').pop()
  const done = call('POST', `/api/mock-gateway/orders/${orderId}/pay`, { outcome: 'success', method: 'upi' }, { name: 'pay' })
  if (check(done, { paid: (r) => r.status === 200 })) paid.add(1)
  journey.add(Date.now() - started)
}

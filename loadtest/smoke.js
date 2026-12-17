// Low-volume check that every read path works under light concurrency.
//   BASE_URL=... VUS=5 DURATION=30s k6 run loadtest/smoke.js
import { check, sleep } from 'k6'
import { call, travelDate, DURATION } from './lib.js'

export const options = {
  vus: Number(__ENV.VUS || 5),
  duration: DURATION,
  thresholds: { http_req_failed: ['rate<0.01'], server_errors: ['count==0'], http_req_duration: ['p(95)<500'] },
}

export default function () {
  const date = travelDate(3)
  check(call('GET', '/', null, { name: 'spa' }), { spa: (r) => r.status === 200 })
  check(call('GET', '/api/stations?q=del', null, { name: 'stations' }), { stations: (r) => r.status === 200 })
  check(call('GET', `/api/trains/search?from=NDLS&to=MMCT&date=${date}`, null, { name: 'search' }), { search: (r) => r.status === 200 })
  check(call('GET', '/api/queue', null, { name: 'queue' }), { queue: (r) => r.status === 200 })
  check(call('GET', '/api/pnr/0000000000', null, { name: 'pnr' }), { pnr: (r) => r.status === 404 })
  sleep(1)
}

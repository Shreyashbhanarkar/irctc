// Read-heavy browsing: station lookup -> train search -> seat availability.
// Ramps to VUS, holds for DURATION. This is most of the traffic on a normal day.
import { check, sleep } from 'k6'
import { call, trainsOf, travelDate, ROUTES, VUS, DURATION } from './lib.js'

export const options = {
  scenarios: {
    browse: {
      executor: 'ramping-vus',
      stages: [{ duration: '30s', target: VUS }, { duration: DURATION, target: VUS }, { duration: '15s', target: 0 }],
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'],
    server_errors: ['count==0'],
    'http_req_duration{name:search}': ['p(95)<300'],
    'http_req_duration{name:availability}': ['p(95)<400'],
  },
}

export default function () {
  const [from, to] = ROUTES[Math.floor(Math.random() * ROUTES.length)]
  const date = travelDate(1 + Math.floor(Math.random() * 30))
  call('GET', `/api/stations?q=${from.slice(0, 3).toLowerCase()}`, null, { name: 'stations' })
  const res = call('GET', `/api/trains/search?from=${from}&to=${to}&date=${date}`, null, { name: 'search' })
  check(res, { 'search ok': (r) => r.status === 200 })
  const trains = res.status === 200 ? trainsOf(res) : []
  sleep(1 + Math.random())
  if (trains.length > 0) {
    const train = trains[Math.floor(Math.random() * trains.length)]
    const cls = train.classes[Math.floor(Math.random() * train.classes.length)].code
    const avail = call('GET', `/api/availability?train=${train.number}&date=${date}&from=${from}&to=${to}&class=${cls}`, null, { name: 'availability' })
    check(avail, { 'availability ok': (r) => r.status === 200 })
  }
  sleep(1 + Math.random() * 2)
}

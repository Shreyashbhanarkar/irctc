// Shared helpers for the k6 scenarios. BASE_URL is the public entry point (SPA + /api).
import http from 'k6/http'
import { sleep } from 'k6'
import { Counter } from 'k6/metrics'

export const BASE = (__ENV.BASE_URL || 'http://localhost:3000').replace(/\/$/, '')
export const VUS = Number(__ENV.VUS || 50)
export const DURATION = __ENV.DURATION || '2m'
export const serverErrors = new Counter('server_errors')

// 404 (unknown PNR), 409 (sold out) and 429 (rate limited, retried) are expected
// answers, not failures; http_req_failed should only count real errors.
http.setResponseCallback(http.expectedStatuses({ min: 200, max: 399 }, 404, 409, 429))

// Busy pairs from the seed timetable.
export const ROUTES = [['NDLS', 'MMCT'], ['MMCT', 'NDLS'], ['PUNE', 'NDLS'], ['NDLS', 'HWH'], ['SBC', 'MAS'], ['MAS', 'SBC']]

export function travelDate(daysAhead = 7) {
  return new Date(Date.now() + daysAhead * 86400000).toISOString().slice(0, 10)
}

/** JSON request that waits out 429s (rate limits are part of the system, not failures). */
export function call(method, path, body, { token, headers = {}, name } = {}) {
  const params = { headers: { 'Content-Type': 'application/json', ...headers }, tags: { name: name || path } }
  if (token) params.headers.Authorization = `Bearer ${token}`
  for (let attempt = 0; attempt < 20; attempt++) {
    const res = http.request(method, `${BASE}${path}`, body ? JSON.stringify(body) : null, params)
    if (res.status >= 500) serverErrors.add(1)
    if (res.status !== 429) return res
    sleep(Number(res.headers['Retry-After'] || 1))
  }
  throw new Error(`${name || path}: still rate limited`)
}

export function register(i) {
  const res = call('POST', '/api/auth/register', {
    fullName: 'Load Test',
    email: `load-${Date.now()}-${i}-${Math.floor(Math.random() * 1e6)}@example.com`,
    mobile: `9${String(Math.floor(Math.random() * 1e9)).padStart(9, '0')}`,
    password: `Lt-${Math.random().toString(36).slice(2)}9a`,
  }, { name: 'register' })
  if (res.status !== 201) throw new Error(`register failed: ${res.status} ${res.body}`)
  return res.json('accessToken')
}

export function trainsOf(res) {
  const body = res.json()
  return Array.isArray(body) ? body : body.trains || body.items || []
}

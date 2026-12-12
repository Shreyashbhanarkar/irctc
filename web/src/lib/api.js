/**
 * Thin fetch wrapper for the RailBook API (same origin, under /api).
 * - Parses RFC 9457 problem details into ApiError (with field errors).
 * - Attaches the in-memory access token for authenticated calls and retries
 *   once after a silent refresh when the token has expired.
 */

export class ApiError extends Error {
  constructor(status, problem) {
    super(problem?.detail || problem?.title || `Request failed (${status})`)
    this.name = 'ApiError'
    this.status = status
    this.code = problem?.code ?? null
    this.fieldErrors = normalizeFieldErrors(problem?.errors)
  }
}

let accessToken = null
let refreshHandler = null

export function setAccessToken(token) {
  accessToken = token
}

/** Registers the function used to obtain a fresh access token on 401. */
export function setRefreshHandler(handler) {
  refreshHandler = handler
}

export async function api(path, { method = 'GET', body, auth = false, signal, headers } = {}) {
  let response = await send(path, { method, body, auth, signal, headers })

  if (response.status === 401 && auth && refreshHandler) {
    const refreshed = await refreshHandler()
    if (refreshed) {
      response = await send(path, { method, body, auth, signal, headers })
    }
  }

  if (response.status === 204) return null

  const isJson = response.headers.get('content-type')?.includes('json')
  const data = isJson ? await response.json() : null

  if (!response.ok) throw new ApiError(response.status, data)
  return data
}

function send(path, { method, body, auth, signal, headers: extra }) {
  const headers = { Accept: 'application/json', ...extra }
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  if (auth && accessToken) headers.Authorization = `Bearer ${accessToken}`

  return fetch(path, {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
    credentials: 'same-origin',
    signal,
  })
}

/** { FullName: ['...'] } -> { fullName: '...' } (first message per field). */
function normalizeFieldErrors(errors) {
  if (!errors || typeof errors !== 'object') return {}
  return Object.fromEntries(
    Object.entries(errors).map(([key, messages]) => [
      key.charAt(0).toLowerCase() + key.slice(1),
      Array.isArray(messages) ? messages[0] : String(messages),
    ]),
  )
}

/** Builds a query string, skipping empty values. */
export function query(params) {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && value !== '') search.set(key, value)
  }
  const text = search.toString()
  return text ? `?${text}` : ''
}

import { serverUrl } from './config'

export class ApiError extends Error {
  constructor(status, problem) {
    super(problem?.detail || problem?.title || (status === 0 ? 'Can’t reach the server. Check your connection or the server address in Account.' : `Request failed (${status})`))
    this.status = status
    this.code = problem?.code ?? null
    this.fieldErrors = Object.fromEntries(
      Object.entries(problem?.errors ?? {}).map(([k, v]) => [k.charAt(0).toLowerCase() + k.slice(1), Array.isArray(v) ? v[0] : String(v)]),
    )
  }
}

let accessToken = null
let refreshHandler = null

export const setAccessToken = (token) => (accessToken = token)
export const setRefreshHandler = (handler) => (refreshHandler = handler)

export async function api(path, { method = 'GET', body, auth = false, headers } = {}) {
  let response = await send(path, { method, body, auth, headers })
  if (response.status === 401 && auth && refreshHandler && (await refreshHandler())) {
    response = await send(path, { method, body, auth, headers })
  }
  if (response.status === 204) return null
  const isJson = response.headers.get('content-type')?.includes('json')
  const data = isJson ? await response.json() : null
  if (!response.ok) throw new ApiError(response.status, data)
  return data
}

async function send(path, { method, body, auth, headers: extra }) {
  const headers = { Accept: 'application/json', ...extra }
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  if (auth && accessToken) headers.Authorization = `Bearer ${accessToken}`
  try {
    return await fetch(serverUrl() + path, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      credentials: 'include',
    })
  } catch {
    throw new ApiError(0, null)
  }
}

export function query(params) {
  const parts = Object.entries(params)
    .filter(([, v]) => v !== undefined && v !== null && v !== '')
    .map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(v)}`)
  return parts.length ? `?${parts.join('&')}` : ''
}

export function newIdempotencyKey() {
  const hex = () => Math.floor(Math.random() * 0x10000).toString(16).padStart(4, '0')
  return `${hex()}${hex()}-${hex()}-4${hex().slice(1)}-${hex()}-${hex()}${hex()}${hex()}`
}

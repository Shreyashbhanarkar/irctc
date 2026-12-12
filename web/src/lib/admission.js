/**
 * Waiting-room admission pass, kept for the tab's session only. The gateway
 * checks it (bound to the signed-in user and the current window) on booking
 * creation while a Tatkal window is open.
 */
const KEY = 'rb_admission'

export const ADMISSION_HEADER = 'X-Admission-Pass'

export function savePass(pass, expiresAt) {
  sessionStorage.setItem(KEY, JSON.stringify({ pass, expiresAt }))
}

export function clearPass() {
  sessionStorage.removeItem(KEY)
}

/** The stored pass if it is still valid for at least a few seconds, else null. */
export function currentPass(now = Date.now()) {
  try {
    const stored = JSON.parse(sessionStorage.getItem(KEY) ?? 'null')
    return stored && new Date(stored.expiresAt).getTime() - now > 5_000 ? stored.pass : null
  } catch {
    return null
  }
}

export function admissionHeaders() {
  const pass = currentPass()
  return pass ? { [ADMISSION_HEADER]: pass } : {}
}

/** Only same-site paths are allowed as a return address (no open redirects). */
export function safeNext(value, fallback = '/') {
  return typeof value === 'string' && value.startsWith('/') && !value.startsWith('//') && !value.startsWith('/\\') ? value : fallback
}

export function queuePath(next) {
  return `/queue?next=${encodeURIComponent(next)}`
}

/** "about 3 min" style wait text from seconds. */
export function formatWait(seconds) {
  if (seconds == null) return '—'
  if (seconds < 60) return 'Under a minute'
  const minutes = Math.round(seconds / 60)
  if (minutes < 60) return `About ${minutes} min`
  const hours = Math.floor(minutes / 60)
  return `About ${hours} h ${minutes % 60} min`
}

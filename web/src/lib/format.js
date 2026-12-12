/**
 * Formatting helpers. The API sends railway times as IST wall-clock values
 * without an offset ("2026-12-19T17:20:00"); we parse them as plain parts so
 * the user's own time zone never shifts them.
 */

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']

const rupees = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 0 })

/** "2026-12-19" or "2026-12-19T17:20:00" -> { y, m, d, hh, mm, weekday } */
export function parseLocal(value) {
  const [datePart, timePart = '00:00'] = value.split('T')
  const [y, m, d] = datePart.split('-').map(Number)
  const [hh, mm] = timePart.split(':').map(Number)
  const weekday = new Date(Date.UTC(y, m - 1, d)).getUTCDay()
  return { y, m, d, hh, mm, weekday }
}

export function formatTime(value) {
  const { hh, mm } = parseLocal(value)
  return `${String(hh).padStart(2, '0')}:${String(mm).padStart(2, '0')}`
}

/** "Sat, 19 Dec" */
export function formatShortDate(value) {
  const { d, m, weekday } = parseLocal(value)
  return `${WEEKDAYS[weekday]}, ${d} ${MONTHS[m - 1]}`
}

/** "Saturday, 19 December 2026" */
export function formatLongDate(value) {
  const { y, m, d } = parseLocal(value)
  return new Intl.DateTimeFormat('en-IN', {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
    timeZone: 'UTC',
  }).format(new Date(Date.UTC(y, m - 1, d)))
}

/** 932 -> "15h 32m" */
export function formatDuration(minutes) {
  const h = Math.floor(minutes / 60)
  const m = minutes % 60
  if (h === 0) return `${m}m`
  return m === 0 ? `${h}h` : `${h}h ${String(m).padStart(2, '0')}m`
}

export function formatFare(amount) {
  return rupees.format(amount)
}

export function formatDistance(km) {
  return `${new Intl.NumberFormat('en-IN').format(km)} km`
}

/** Today's date in IST as "YYYY-MM-DD" regardless of the browser's zone. */
export function todayIst() {
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Kolkata',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(new Date())
}

export function addDays(isoDate, days) {
  const { y, m, d } = parseLocal(isoDate)
  const date = new Date(Date.UTC(y, m - 1, d + days))
  return date.toISOString().slice(0, 10)
}

/** Days between two "YYYY-MM-DD" dates (b - a). */
export function daysBetween(a, b) {
  const pa = parseLocal(a)
  const pb = parseLocal(b)
  return Math.round((Date.UTC(pb.y, pb.m - 1, pb.d) - Date.UTC(pa.y, pa.m - 1, pa.d)) / 86_400_000)
}

export const ADVANCE_RESERVATION_DAYS = 120

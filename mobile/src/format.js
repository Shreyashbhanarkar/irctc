const pad = (n) => String(n).padStart(2, '0')
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
const DAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']

export const rupees = (n) => '₹' + Number(n ?? 0).toLocaleString('en-IN', { maximumFractionDigits: 2 })

/** "2026-12-22T03:30:00" (local railway time) -> "03:30" */
export const time = (local) => (local ? local.slice(11, 16) : '—')

export function isoDate(d) {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`
}

/** "2026-12-22" or local datetime -> "Tue, 22 Dec" */
export function dayLabel(value) {
  const [y, m, d] = value.slice(0, 10).split('-').map(Number)
  const date = new Date(y, m - 1, d)
  return `${DAYS[date.getDay()]}, ${d} ${MONTHS[m - 1]}`
}

export function duration(minutes) {
  return `${Math.floor(minutes / 60)}h ${pad(minutes % 60)}m`
}

/** Instant (with offset) shown in IST: "22 Dec, 14:05" */
export function istInstant(instant) {
  const d = new Date(new Date(instant).getTime() + 330 * 60000)
  return `${d.getUTCDate()} ${MONTHS[d.getUTCMonth()]}, ${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())}`
}

export function countdown(seconds) {
  return `${Math.floor(seconds / 60)}:${pad(seconds % 60)}`
}

export const secondsUntil = (instant, now = Date.now()) => Math.max(0, Math.floor((new Date(instant).getTime() - now) / 1000))

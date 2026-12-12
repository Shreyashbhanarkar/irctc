/** Booking vocabulary shared by the booking pages. Mirrors the booking service. */

export const QUOTAS = {
  GN: 'General',
  TQ: 'Tatkal',
  LD: 'Ladies',
  SS: 'Senior citizen',
}

export const MAX_PASSENGERS = { GN: 6, TQ: 4, LD: 6, SS: 2 }

const BERTHS = {
  LB: 'Lower',
  MB: 'Middle',
  UB: 'Upper',
  SL: 'Side lower',
  SU: 'Side upper',
  WS: 'Window',
  MS: 'Middle',
  AS: 'Aisle',
}

/** Berth types that exist in each class, in the order a passenger would think of them. */
const BERTHS_BY_CLASS = {
  '1A': ['LB', 'UB'],
  '2A': ['LB', 'UB', 'SL', 'SU'],
  '3A': ['LB', 'MB', 'UB', 'SL', 'SU'],
  '3E': ['LB', 'MB', 'UB', 'SL', 'SU'],
  SL: ['LB', 'MB', 'UB', 'SL', 'SU'],
  CC: ['WS', 'MS', 'AS'],
  EC: ['WS', 'AS'],
  '2S': ['WS', 'MS', 'AS'],
}

export function berthOptions(travelClass) {
  return (BERTHS_BY_CLASS[travelClass] ?? []).map((code) => ({ code, name: BERTHS[code] }))
}

export function isSeatClass(travelClass) {
  return ['CC', 'EC', '2S'].includes(travelClass)
}

export const GENDERS = [
  { code: 'F', name: 'Female' },
  { code: 'M', name: 'Male' },
  { code: 'T', name: 'Transgender' },
]

export const STATUS = {
  PENDING_PAYMENT: { label: 'Awaiting payment', tone: 'warning' },
  CONFIRMED: { label: 'Confirmed', tone: 'success' },
  WAITING: { label: 'RAC / Waitlisted', tone: 'warning' },
  CANCELLED: { label: 'Cancelled', tone: 'neutral' },
  EXPIRED: { label: 'Hold expired', tone: 'neutral' },
  RELEASED: { label: 'Cancelled before payment', tone: 'neutral' },
}

const ACTIVE = ['CNF', 'HELD', 'RAC', 'WL']

export function isActivePassenger(passenger) {
  return ACTIVE.includes(passenger.status)
}

/** Badge key for a booking: a paid ticket with anyone still on RAC or the waiting list isn't "confirmed" yet. */
export function ticketStatus(booking) {
  if (booking.status === 'CONFIRMED' && booking.passengers.some((p) => p.status === 'RAC' || p.status === 'WL')) return 'WAITING'
  return booking.status
}

/** "CNF", "RAC 3", "WL 12". */
export function statusLabel(status, position) {
  return position ? `${status} ${position}` : status
}

/** "S1 / 23 / Lower" for an allocated passenger (a RAC passenger's shared side lower included). */
export function berthLabel(passenger) {
  if (!passenger.coach) return '—'
  const label = [passenger.coach, passenger.seat, passenger.berthName].filter(Boolean).join(' / ')
  return label
}

/**
 * What a quota offers right now: berths, RAC, the next waitlist number, or
 * nothing ("Regret"). Tone drives the colour.
 */
export function quotaStatus(quota) {
  switch (quota.status) {
    case 'AVAILABLE':
      return { text: `Available ${quota.available}`, short: `${quota.available} left`, tone: 'available' }
    case 'RAC':
      return { text: `RAC ${quota.rac}`, short: 'RAC', tone: 'waiting' }
    case 'WL':
      return { text: `WL ${quota.waitlist + 1}`, short: `WL ${quota.waitlist + 1}`, tone: 'waiting' }
    default:
      return { text: 'Regret', short: 'full', tone: 'full' }
  }
}

export function isBookable(quota) {
  return quota.open && quota.status !== 'REGRET'
}

/** Seconds left until an ISO instant, never negative. */
export function secondsUntil(instant, now = Date.now()) {
  return Math.max(0, Math.floor((new Date(instant).getTime() - now) / 1000))
}

export function formatCountdown(seconds) {
  const m = Math.floor(seconds / 60)
  const s = seconds % 60
  return `${m}:${String(s).padStart(2, '0')}`
}

/** "2026-12-19T09:30:00+05:30" -> "19 Dec, 09:30" in IST. */
export function formatIstInstant(instant) {
  return new Intl.DateTimeFormat('en-IN', {
    timeZone: 'Asia/Kolkata',
    day: 'numeric',
    month: 'short',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
  }).format(new Date(instant))
}

/**
 * Splits API field errors ("passengers[1].Name") into form-level and
 * per-passenger maps: { form: {...}, passengers: [{ name: '...' }, ...] }.
 */
export function splitFieldErrors(fieldErrors) {
  const result = { form: {}, passengers: [] }
  for (const [key, message] of Object.entries(fieldErrors ?? {})) {
    const match = /^passengers\[(\d+)\]\.(\w+)$/i.exec(key)
    if (match) {
      const index = Number(match[1])
      const field = match[2].charAt(0).toLowerCase() + match[2].slice(1)
      result.passengers[index] = { ...result.passengers[index], [field]: message }
    } else {
      result.form[key] = message
    }
  }
  return result
}

/** Random key that makes a booking request safe to retry (crypto.randomUUID needs a secure context). */
export function newIdempotencyKey() {
  if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID()
  const bytes = globalThis.crypto.getRandomValues(new Uint8Array(16))
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('')
}

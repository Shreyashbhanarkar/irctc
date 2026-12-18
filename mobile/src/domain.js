export const QUOTAS = { GN: 'General', TQ: 'Tatkal', LD: 'Ladies', SS: 'Senior citizen' }
export const MAX_PASSENGERS = { GN: 6, TQ: 4, LD: 6, SS: 2 }

export const CLASSES = [
  { code: '', name: 'All classes' },
  { code: '1A', name: 'AC First' },
  { code: '2A', name: 'AC 2 Tier' },
  { code: '3A', name: 'AC 3 Tier' },
  { code: '3E', name: 'AC 3 Economy' },
  { code: 'SL', name: 'Sleeper' },
  { code: 'CC', name: 'Chair Car' },
  { code: 'EC', name: 'Exec Chair' },
  { code: '2S', name: 'Second Sitting' },
]

const BERTHS = { LB: 'Lower', MB: 'Middle', UB: 'Upper', SL: 'Side lower', SU: 'Side upper', WS: 'Window', MS: 'Middle', AS: 'Aisle' }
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
export const berthOptions = (cls) => (BERTHS_BY_CLASS[cls] ?? []).map((code) => ({ code, name: BERTHS[code] }))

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

export function ticketStatus(booking) {
  if (booking.status === 'CONFIRMED' && booking.passengers.some((p) => p.status === 'RAC' || p.status === 'WL')) return 'WAITING'
  return booking.status
}

export const statusLabel = (status, position) => (position ? `${status} ${position}` : status)
export const isActivePassenger = (p) => ['CNF', 'HELD', 'RAC', 'WL'].includes(p.status)

export function berthLabel(p) {
  if (!p.coach) return '—'
  return [p.coach, p.seat, p.berthName].filter(Boolean).join(' / ')
}

export function quotaStatus(q) {
  switch (q.status) {
    case 'AVAILABLE':
      return { text: `Available ${q.available}`, tone: 'success' }
    case 'RAC':
      return { text: `RAC ${q.rac}`, tone: 'warning' }
    case 'WL':
      return { text: `WL ${q.waitlist + 1}`, tone: 'warning' }
    default:
      return { text: 'Regret', tone: 'danger' }
  }
}

export const isBookable = (q) => q.open && q.status !== 'REGRET'

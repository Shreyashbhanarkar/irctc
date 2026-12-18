import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { api, query } from '../../lib/api.js'

/** Admin list/detail reads. Lists keep the previous page on screen while the next one loads. */
export function useAdmin(path, params = {}, options = {}) {
  const url = `/api/admin/${path}${query(params)}`
  return useQuery({
    queryKey: ['admin', path, params],
    queryFn: ({ signal }) => api(url, { auth: true, signal }),
    placeholderData: keepPreviousData,
    ...options,
  })
}

export const PAYMENT_STATUS = {
  CREATED: { label: 'Open', tone: 'warning' },
  SUCCEEDED: { label: 'Captured', tone: 'success' },
  FAILED: { label: 'Failed', tone: 'danger' },
  PARTIALLY_REFUNDED: { label: 'Part refunded', tone: 'neutral' },
  REFUNDED: { label: 'Refunded', tone: 'neutral' },
}

export const BOOKING_STATUS = {
  PENDING_PAYMENT: { label: 'Awaiting payment', tone: 'warning' },
  CONFIRMED: { label: 'Confirmed', tone: 'success' },
  CANCELLED: { label: 'Cancelled', tone: 'neutral' },
  EXPIRED: { label: 'Hold expired', tone: 'neutral' },
  RELEASED: { label: 'Released', tone: 'neutral' },
}

const dateTime = new Intl.DateTimeFormat('en-IN', {
  day: 'numeric',
  month: 'short',
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
  timeZone: 'Asia/Kolkata',
})

/** Instant -> "19 Dec, 17:20" in IST. */
export function formatInstant(value) {
  return value ? dateTime.format(new Date(value)) : '—'
}

const compact = new Intl.NumberFormat('en-IN', { notation: 'compact', maximumFractionDigits: 1 })

export function formatCompact(n) {
  return compact.format(n ?? 0)
}

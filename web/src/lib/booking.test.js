import { describe, expect, it } from 'vitest'
import { berthLabel, berthOptions, formatCountdown, isBookable, quotaStatus, secondsUntil, splitFieldErrors, statusLabel, ticketStatus } from './booking.js'

describe('booking helpers', () => {
  it('offers only berths that exist in the class', () => {
    expect(berthOptions('2A').map((b) => b.code)).toEqual(['LB', 'UB', 'SL', 'SU'])
    expect(berthOptions('CC').map((b) => b.name)).toEqual(['Window', 'Middle', 'Aisle'])
  })

  it('formats allocated berths and leaves unallocated ones blank', () => {
    expect(berthLabel({ coach: 'S1', seat: 23, berthName: 'Lower' })).toBe('S1 / 23 / Lower')
    expect(berthLabel({ coach: null })).toBe('—')
  })

  it('labels waiting passengers with their number', () => {
    expect(statusLabel('WL', 12)).toBe('WL 12')
    expect(statusLabel('CNF', null)).toBe('CNF')
  })

  it('calls a paid ticket with waiting passengers waitlisted, not confirmed', () => {
    const passengers = [{ status: 'CNF' }, { status: 'WL' }]
    expect(ticketStatus({ status: 'CONFIRMED', passengers })).toBe('WAITING')
    expect(ticketStatus({ status: 'CONFIRMED', passengers: [{ status: 'CNF' }, { status: 'CAN' }] })).toBe('CONFIRMED')
    expect(ticketStatus({ status: 'PENDING_PAYMENT', passengers })).toBe('PENDING_PAYMENT')
  })

  it('describes quota availability like the railway does', () => {
    expect(quotaStatus({ status: 'AVAILABLE', available: 23 }).text).toBe('Available 23')
    expect(quotaStatus({ status: 'RAC', available: 0, rac: 4 }).text).toBe('RAC 4')
    expect(quotaStatus({ status: 'WL', available: 0, waitlist: 6 }).text).toBe('WL 7')
    expect(quotaStatus({ status: 'REGRET' }).text).toBe('Regret')
    expect(isBookable({ open: true, status: 'WL' })).toBe(true)
    expect(isBookable({ open: true, status: 'REGRET' })).toBe(false)
    expect(isBookable({ open: false, status: 'AVAILABLE' })).toBe(false)
  })

  it('counts down to the hold expiry and stops at zero', () => {
    const now = Date.parse('2026-12-12T10:00:00Z')
    expect(secondsUntil('2026-12-12T10:09:30Z', now)).toBe(570)
    expect(secondsUntil('2026-12-12T09:59:00Z', now)).toBe(0)
    expect(formatCountdown(570)).toBe('9:30')
    expect(formatCountdown(5)).toBe('0:05')
  })

  it('routes passenger field errors to the right passenger', () => {
    const split = splitFieldErrors({ 'passengers[1].Age': 'Too young', passengers: 'Add one', quota: 'Bad' })
    expect(split.passengers[1]).toEqual({ age: 'Too young' })
    expect(split.passengers[0]).toBeUndefined()
    expect(split.form).toEqual({ passengers: 'Add one', quota: 'Bad' })
  })
})

import { describe, expect, it } from 'vitest'
import { berthLabel, berthOptions, formatCountdown, secondsUntil, splitFieldErrors } from './booking.js'

describe('booking helpers', () => {
  it('offers only berths that exist in the class', () => {
    expect(berthOptions('2A').map((b) => b.code)).toEqual(['LB', 'UB', 'SL', 'SU'])
    expect(berthOptions('CC').map((b) => b.name)).toEqual(['Window', 'Middle', 'Aisle'])
  })

  it('formats allocated berths and leaves unallocated ones blank', () => {
    expect(berthLabel({ coach: 'S1', seat: 23, berthName: 'Lower' })).toBe('S1 / 23 / Lower')
    expect(berthLabel({ coach: null })).toBe('—')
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

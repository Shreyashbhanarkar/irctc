import { describe, expect, it } from 'vitest'
import { addDays, daysBetween, formatDuration, formatFare, formatShortDate, formatTime } from './format.js'

describe('format', () => {
  it('reads IST wall-clock times without shifting them', () => {
    expect(formatTime('2026-12-19T17:20:00')).toBe('17:20')
    expect(formatShortDate('2026-12-19T00:30:00')).toBe('Sat, 19 Dec')
  })

  it('formats durations compactly', () => {
    expect(formatDuration(45)).toBe('45m')
    expect(formatDuration(120)).toBe('2h')
    expect(formatDuration(932)).toBe('15h 32m')
    expect(formatDuration(605)).toBe('10h 05m')
  })

  it('formats fares in rupees with Indian digit grouping', () => {
    expect(formatFare(125000)).toBe('₹1,25,000')
  })

  it('does date arithmetic across month and year ends', () => {
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01')
    expect(daysBetween('2026-12-30', '2027-01-02')).toBe(3)
  })
})

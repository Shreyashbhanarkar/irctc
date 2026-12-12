import { describe, expect, it } from 'vitest'
import { applyFilters, departureWindow, facets, sortTrains } from './trains.js'

const train = (number, departure, arrival, durationMinutes, type, fares) => ({
  number,
  departure,
  arrival,
  durationMinutes,
  type,
  classes: Object.entries(fares).map(([code, fare]) => ({ code, name: code, fare })),
})

const trains = [
  train('12952', '2026-12-16T16:55:00', '2026-12-17T08:35:00', 940, 'Rajdhani', { '1A': 6595, '3A': 2725 }),
  train('12904', '2026-12-16T03:30:00', '2026-12-16T23:50:00', 1220, 'Superfast', { SL: 760, '3A': 2000 }),
]

const none = { classes: new Set(), windows: new Set(), types: new Set() }

describe('results helpers', () => {
  it('buckets departures into time windows', () => {
    expect(departureWindow(trains[0])).toBe('afternoon')
    expect(departureWindow(trains[1])).toBe('early')
  })

  it('filters by class, window and type together', () => {
    expect(applyFilters(trains, { ...none, classes: new Set(['SL']) }).map((t) => t.number)).toEqual(['12904'])
    expect(applyFilters(trains, { ...none, types: new Set(['Rajdhani']), windows: new Set(['early']) })).toEqual([])
    expect(applyFilters(trains, none)).toHaveLength(2)
  })

  it('sorts by the chosen key without mutating input', () => {
    expect(sortTrains(trains, 'departure').map((t) => t.number)).toEqual(['12904', '12952'])
    expect(sortTrains(trains, 'duration').map((t) => t.number)).toEqual(['12952', '12904'])
    expect(sortTrains(trains, 'fare').map((t) => t.number)).toEqual(['12904', '12952'])
    expect(trains[0].number).toBe('12952')
  })

  it('counts facet values present in results', () => {
    const f = facets(trains)
    expect(f.classes.get('3A').count).toBe(2)
    expect(f.types.get('Superfast')).toBe(1)
    expect(f.windows.get('night')).toBe(0)
  })
})

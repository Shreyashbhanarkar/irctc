/** Pure helpers for the results page (filtering, sorting, grouping). */

export const DEPARTURE_WINDOWS = [
  { id: 'early', label: 'Early morning', range: '00:00 – 06:00', from: 0, to: 6 },
  { id: 'morning', label: 'Morning', range: '06:00 – 12:00', from: 6, to: 12 },
  { id: 'afternoon', label: 'Afternoon', range: '12:00 – 18:00', from: 12, to: 18 },
  { id: 'night', label: 'Night', range: '18:00 – 24:00', from: 18, to: 24 },
]

export const SORTS = {
  departure: { label: 'Departure (earliest)', compare: (a, b) => a.departure.localeCompare(b.departure) },
  arrival: { label: 'Arrival (earliest)', compare: (a, b) => a.arrival.localeCompare(b.arrival) },
  duration: { label: 'Duration (shortest)', compare: (a, b) => a.durationMinutes - b.durationMinutes },
  fare: { label: 'Fare (lowest)', compare: (a, b) => lowestFare(a) - lowestFare(b) },
}

export function lowestFare(train) {
  return Math.min(...train.classes.map((c) => c.fare))
}

export function departureWindow(train) {
  const hour = Number(train.departure.slice(11, 13))
  return DEPARTURE_WINDOWS.find((w) => hour >= w.from && hour < w.to).id
}

/** filters: { classes: Set, windows: Set, types: Set } — empty set = no filter. */
export function applyFilters(trains, filters) {
  return trains.filter(
    (t) =>
      (filters.classes.size === 0 || t.classes.some((c) => filters.classes.has(c.code))) &&
      (filters.windows.size === 0 || filters.windows.has(departureWindow(t))) &&
      (filters.types.size === 0 || filters.types.has(t.type)),
  )
}

export function sortTrains(trains, sortKey) {
  return [...trains].sort(SORTS[sortKey]?.compare ?? SORTS.departure.compare)
}

/** Facet values present in the results, with counts. */
export function facets(trains) {
  const classes = new Map()
  const types = new Map()
  const windows = new Map(DEPARTURE_WINDOWS.map((w) => [w.id, 0]))
  for (const train of trains) {
    for (const c of train.classes) classes.set(c.code, { name: c.name, count: (classes.get(c.code)?.count ?? 0) + 1 })
    types.set(train.type, (types.get(train.type) ?? 0) + 1)
    windows.set(departureWindow(train), windows.get(departureWindow(train)) + 1)
  }
  return { classes, types, windows }
}

import { useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { api, query } from '../lib/api.js'
import { ADVANCE_RESERVATION_DAYS, addDays, daysBetween, formatLongDate, formatShortDate, todayIst } from '../lib/format.js'
import { DEPARTURE_WINDOWS, SORTS, applyFilters, facets, sortTrains } from '../lib/trains.js'
import { Alert } from '../components/Alert.jsx'
import { Button } from '../components/Button.jsx'
import { SelectInput } from '../components/Field.jsx'
import { SearchForm } from '../components/SearchForm.jsx'
import { TrainCard, TrainCardSkeleton } from './TrainCard.jsx'
import styles from './ResultsPage.module.css'
import { usePageTitle } from '../components/usePageTitle.js'

const EMPTY_FILTERS = { classes: new Set(), windows: new Set(), types: new Set() }

function toggle(set, value) {
  const next = new Set(set)
  if (next.has(value)) next.delete(value)
  else next.add(value)
  return next
}

function DateStrip({ date, onSelect }) {
  const today = todayIst()
  const last = addDays(today, ADVANCE_RESERVATION_DAYS)
  const offset = Math.min(Math.max(daysBetween(today, date) - 2, 0), ADVANCE_RESERVATION_DAYS - 4)
  const days = Array.from({ length: 5 }, (_, i) => addDays(today, offset + i))

  return (
    <nav className={styles.dateStrip} aria-label="Change travel date">
      <button type="button" className={styles.dateArrow} disabled={date <= today} onClick={() => onSelect(addDays(date, -1))} aria-label="Previous day">
        ‹
      </button>
      {days.map((d) => (
        <button key={d} type="button" className={styles.dateItem} aria-current={d === date ? 'date' : undefined} onClick={() => onSelect(d)}>
          {formatShortDate(d)}
        </button>
      ))}
      <button type="button" className={styles.dateArrow} disabled={date >= last} onClick={() => onSelect(addDays(date, 1))} aria-label="Next day">
        ›
      </button>
    </nav>
  )
}

function FilterGroup({ title, children }) {
  return (
    <fieldset className={styles.filterGroup}>
      <legend>{title}</legend>
      {children}
    </fieldset>
  )
}

function Check({ checked, onChange, label, detail, count }) {
  return (
    <label className={styles.check}>
      <input type="checkbox" checked={checked} onChange={onChange} />
      <span className={styles.checkLabel}>
        {label}
        {detail && <span className={styles.checkDetail}>{detail}</span>}
      </span>
      <span className={`${styles.count} num`}>{count}</span>
    </label>
  )
}

export function ResultsPage() {
  const [params, setParams] = useSearchParams()
  const from = params.get('from')
  const to = params.get('to')
  const date = params.get('date')
  const travelClass = params.get('class') ?? ''
  usePageTitle(from && to ? `Trains ${from} to ${to}` : 'Search results')

  const [editing, setEditing] = useState(false)
  const [filters, setFilters] = useState(EMPTY_FILTERS)
  const [sort, setSort] = useState('departure')

  const search = useQuery({
    queryKey: ['search', from, to, date, travelClass],
    queryFn: ({ signal }) => api(`/api/trains/search${query({ from, to, date, class: travelClass })}`, { signal }),
    enabled: Boolean(from && to && date),
    staleTime: 60_000,
  })

  const trains = useMemo(() => search.data?.trains ?? [], [search.data])
  const available = useMemo(() => facets(trains), [trains])
  const visible = useMemo(() => sortTrains(applyFilters(trains, filters), sort), [trains, filters, sort])
  const filtered = filters.classes.size + filters.windows.size + filters.types.size > 0

  function changeDate(next) {
    const updated = new URLSearchParams(params)
    updated.set('date', next)
    setParams(updated)
    setFilters(EMPTY_FILTERS)
  }

  if (!from || !to || !date) {
    return (
      <div className={`container ${styles.page}`}>
        <Alert tone="error" title="Search details are missing.">
          <Link to="/">Start a new search</Link>
        </Alert>
      </div>
    )
  }

  const summary = search.data
  const initial = summary
    ? { from: summary.from, to: summary.to, date, travelClass }
    : { date, travelClass }

  return (
    <>
      <section className={styles.summaryBar} aria-label="Search summary">
        <div className={`container ${styles.summaryInner}`}>
          <div className={styles.summaryText}>
            <h1 className={styles.routeTitle}>
              {summary ? (
                <>
                  {summary.from.name} <span className={styles.routeCode}>{summary.from.code}</span>
                  <span className={styles.routeArrow} aria-label="to">→</span>
                  {summary.to.name} <span className={styles.routeCode}>{summary.to.code}</span>
                </>
              ) : (
                <>
                  {from} <span className={styles.routeArrow} aria-label="to">→</span> {to}
                </>
              )}
            </h1>
            <p className={styles.summaryMeta}>
              {formatLongDate(date)}
              {travelClass && <> · {travelClass} only</>}
            </p>
          </div>
          <Button variant="secondary" size="sm" onClick={() => setEditing((v) => !v)} aria-expanded={editing}>
            {editing ? 'Close' : 'Modify search'}
          </Button>
        </div>
        {editing && (
          <div className={`container ${styles.editForm}`}>
            <SearchForm key={`${from}-${to}-${date}-${travelClass}-${Boolean(summary)}`} initial={initial} compact onSubmitted={() => setEditing(false)} />
          </div>
        )}
        <div className="container">
          <DateStrip date={date} onSelect={changeDate} />
        </div>
      </section>

      <div className={`container ${styles.page}`}>
        <div className={styles.layout}>
          <aside className={styles.filters} aria-label="Filters">
            <div className={styles.filtersHeader}>
              <h2>Filters</h2>
              {filtered && (
                <button type="button" className={styles.clear} onClick={() => setFilters(EMPTY_FILTERS)}>
                  Clear all
                </button>
              )}
            </div>

            <FilterGroup title="Class">
              {[...available.classes].map(([code, { name, count }]) => (
                <Check
                  key={code}
                  label={`${name}`}
                  detail={code}
                  count={count}
                  checked={filters.classes.has(code)}
                  onChange={() => setFilters((f) => ({ ...f, classes: toggle(f.classes, code) }))}
                />
              ))}
              {available.classes.size === 0 && <p className={styles.noOptions}>—</p>}
            </FilterGroup>

            <FilterGroup title="Departure time">
              {DEPARTURE_WINDOWS.map((w) => (
                <Check
                  key={w.id}
                  label={w.label}
                  detail={w.range}
                  count={available.windows.get(w.id)}
                  checked={filters.windows.has(w.id)}
                  onChange={() => setFilters((f) => ({ ...f, windows: toggle(f.windows, w.id) }))}
                />
              ))}
            </FilterGroup>

            <FilterGroup title="Train type">
              {[...available.types].map(([type, count]) => (
                <Check
                  key={type}
                  label={type}
                  count={count}
                  checked={filters.types.has(type)}
                  onChange={() => setFilters((f) => ({ ...f, types: toggle(f.types, type) }))}
                />
              ))}
              {available.types.size === 0 && <p className={styles.noOptions}>—</p>}
            </FilterGroup>
          </aside>

          <section className={styles.results} aria-labelledby="results-heading" aria-busy={search.isPending}>
            <div className={styles.resultsHeader}>
              <h2 id="results-heading" className={styles.resultsCount} aria-live="polite">
                {search.isPending
                  ? 'Searching trains…'
                  : search.isError
                    ? 'Search failed'
                    : filtered
                      ? `${visible.length} of ${trains.length} trains`
                      : `${trains.length} ${trains.length === 1 ? 'train' : 'trains'}`}
              </h2>
              <label className={styles.sort}>
                <span>Sort by</span>
                <SelectInput value={sort} onChange={(e) => setSort(e.target.value)} className={styles.sortSelect}>
                  {Object.entries(SORTS).map(([key, { label }]) => (
                    <option key={key} value={key}>
                      {label}
                    </option>
                  ))}
                </SelectInput>
              </label>
            </div>

            {search.isPending && (
              <div className={styles.list}>
                <TrainCardSkeleton />
                <TrainCardSkeleton />
                <TrainCardSkeleton />
              </div>
            )}

            {search.isError && (
              <Alert
                tone="error"
                title={search.error.status === 400 ? 'Check your search' : "We couldn't load trains"}
                action={
                  search.error.status !== 400 && (
                    <Button variant="secondary" size="sm" onClick={() => search.refetch()}>
                      Retry
                    </Button>
                  )
                }
              >
                {search.error.message}
              </Alert>
            )}

            {search.isSuccess && trains.length === 0 && (
              <div className={styles.empty}>
                <h3>No direct trains on {formatShortDate(date)}</h3>
                <p>Trains on this route may run on other days of the week.</p>
                <div className={styles.emptyActions}>
                  <Button variant="secondary" size="sm" onClick={() => changeDate(addDays(date, 1))}>
                    Try {formatShortDate(addDays(date, 1))}
                  </Button>
                  <Button variant="ghost" size="sm" onClick={() => setEditing(true)}>
                    Change stations
                  </Button>
                </div>
              </div>
            )}

            {search.isSuccess && trains.length > 0 && visible.length === 0 && (
              <div className={styles.empty}>
                <h3>No trains match these filters</h3>
                <div className={styles.emptyActions}>
                  <Button variant="secondary" size="sm" onClick={() => setFilters(EMPTY_FILTERS)}>
                    Clear filters
                  </Button>
                </div>
              </div>
            )}

            {visible.length > 0 && (
              <>
                <div className={styles.list}>
                  {visible.map((train) => (
                    <TrainCard key={train.number} train={train} highlightClass={travelClass} />
                  ))}
                </div>
                <p className={styles.footnote}>Fares are per adult and include reservation charges, superfast surcharge and GST where applicable.</p>
              </>
            )}
          </section>
        </div>
      </div>
    </>
  )
}

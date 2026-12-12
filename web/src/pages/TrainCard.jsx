import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api } from '../lib/api.js'
import { formatDistance, formatDuration, formatFare, formatShortDate, formatTime } from '../lib/format.js'
import { Alert } from '../components/Alert.jsx'
import { Skeleton } from '../components/Skeleton.jsx'
import { Availability } from './Availability.jsx'
import styles from './TrainCard.module.css'

const WEEK = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']

function RunDays({ days }) {
  const runs = new Set(days)
  const label = runs.size === 7 ? 'Runs daily' : `Runs on ${days.join(', ')}`
  return (
    <span className={styles.runDays} aria-label={label} title={label}>
      {WEEK.map((day) => (
        <span key={day} className={runs.has(day) ? styles.dayOn : styles.dayOff} aria-hidden="true">
          {day.charAt(0)}
        </span>
      ))}
    </span>
  )
}

function RouteTable({ number, from, to }) {
  const { data, isPending, isError, refetch } = useQuery({
    queryKey: ['train', number],
    queryFn: ({ signal }) => api(`/api/trains/${number}`, { signal }),
    staleTime: 30 * 60_000,
  })

  if (isPending) {
    return (
      <div className={styles.routeLoading}>
        <Skeleton height={12} width="60%" />
        <Skeleton height={12} width="80%" />
        <Skeleton height={12} width="70%" />
      </div>
    )
  }
  if (isError) {
    return (
      <div className={styles.routeError}>
        <Alert tone="error" title="Couldn't load the route." action={<button type="button" className={styles.linkButton} onClick={() => refetch()}>Retry</button>} />
      </div>
    )
  }

  return (
    <div className={styles.routeWrap}>
      <table className={styles.route}>
        <caption className="visually-hidden">Stops for train {number}</caption>
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col">Station</th>
            <th scope="col">Arrives</th>
            <th scope="col">Departs</th>
            <th scope="col">Halt</th>
            <th scope="col">Day</th>
            <th scope="col" className={styles.right}>Distance</th>
          </tr>
        </thead>
        <tbody>
          {data.stops.map((stop) => {
            const onJourney = stop.station.code === from || stop.station.code === to
            return (
              <tr key={stop.seq} className={onJourney ? styles.journeyStop : undefined}>
                <td className="num">{stop.seq + 1}</td>
                <td>
                  <span className={styles.stopName}>{stop.station.name}</span> <span className={`${styles.stopCode} num`}>{stop.station.code}</span>
                </td>
                <td className="num">{stop.arrival ?? 'Starts'}</td>
                <td className="num">{stop.departure ?? 'Ends'}</td>
                <td className="num">{stop.haltMinutes != null ? `${stop.haltMinutes}m` : '—'}</td>
                <td className="num">{stop.day}</td>
                <td className={`num ${styles.right}`}>{formatDistance(stop.distanceKm)}</td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}

export function TrainCard({ train, highlightClass }) {
  const [showRoute, setShowRoute] = useState(false)
  const [selectedClass, setSelectedClass] = useState(null)
  const routeId = `route-${train.number}`
  const availabilityId = `availability-${train.number}`

  return (
    <article className={styles.card} aria-labelledby={`train-${train.number}`}>
      <header className={styles.header}>
        <h3 id={`train-${train.number}`} className={styles.title}>
          <span className={`${styles.number} num`}>{train.number}</span>
          <span className={styles.name}>{train.name}</span>
        </h3>
        <span className={styles.type}>{train.type}</span>
        <RunDays days={train.runDays} />
      </header>

      <div className={styles.journey}>
        <div className={styles.endpoint}>
          <span className={`${styles.time} num`}>{formatTime(train.departure)}</span>
          <span className={styles.station}>
            <span className={`${styles.code} num`}>{train.from.code}</span> {train.from.name}
          </span>
          <span className={styles.date}>{formatShortDate(train.departure)}</span>
        </div>

        <div className={styles.middle} aria-label={`Journey time ${formatDuration(train.durationMinutes)}, ${formatDistance(train.distanceKm)}`}>
          <span className={`${styles.duration} num`}>{formatDuration(train.durationMinutes)}</span>
          <span className={styles.line} aria-hidden="true" />
          <span className={`${styles.distance} num`}>{formatDistance(train.distanceKm)}</span>
        </div>

        <div className={`${styles.endpoint} ${styles.endpointEnd}`}>
          <span className={`${styles.time} num`}>{formatTime(train.arrival)}</span>
          <span className={styles.station}>
            <span className={`${styles.code} num`}>{train.to.code}</span> {train.to.name}
          </span>
          <span className={styles.date}>{formatShortDate(train.arrival)}</span>
        </div>
      </div>

      <ul className={styles.classes} aria-label="Classes and fares. Choose one to check availability.">
        {train.classes.map((c) => {
          const selected = selectedClass === c.code
          return (
            <li key={c.code}>
              <button
                type="button"
                className={`${styles.classTile} ${selected || (!selectedClass && highlightClass === c.code) ? styles.classTileActive : ''}`}
                aria-pressed={selected}
                aria-controls={availabilityId}
                onClick={() => setSelectedClass(selected ? null : c.code)}
              >
                <span className={styles.classCode}>{c.code}</span>
                <span className={styles.className}>{c.name}</span>
                <span className={`${styles.fare} num`}>{formatFare(c.fare)}</span>
              </button>
            </li>
          )
        })}
      </ul>

      <div id={availabilityId}>
        {selectedClass && (
          <Availability
            train={train.number}
            date={train.departure.slice(0, 10)}
            from={train.from.code}
            to={train.to.code}
            travelClass={selectedClass}
          />
        )}
      </div>

      <footer className={styles.footer}>
        <button type="button" className={styles.linkButton} aria-expanded={showRoute} aria-controls={routeId} onClick={() => setShowRoute((v) => !v)}>
          {showRoute ? 'Hide route' : 'View route'}
          <svg width="12" height="12" viewBox="0 0 12 12" aria-hidden="true" className={showRoute ? styles.chevronUp : undefined}>
            <path d="M3 4.5 6 7.5 9 4.5" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
          </svg>
        </button>
      </footer>

      {showRoute && (
        <div id={routeId}>
          <RouteTable number={train.number} from={train.from.code} to={train.to.code} />
        </div>
      )}
    </article>
  )
}

export function TrainCardSkeleton() {
  return (
    <div className={styles.card} aria-hidden="true">
      <div className={styles.header}>
        <Skeleton width={260} height={16} />
      </div>
      <div className={styles.journey}>
        <Skeleton width={90} height={28} />
        <Skeleton width={120} height={12} />
        <Skeleton width={90} height={28} />
      </div>
      <div className={styles.classes}>
        <Skeleton width={150} height={52} />
        <Skeleton width={150} height={52} />
        <Skeleton width={150} height={52} />
      </div>
    </div>
  )
}

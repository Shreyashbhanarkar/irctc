import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError } from '../lib/api.js'
import { formatFare } from '../lib/format.js'
import { TRAVEL_CLASSES } from '../lib/classes.js'
import { berthLabel, formatCountdown, formatIstInstant, QUOTAS, secondsUntil } from '../lib/booking.js'
import { Alert } from '../components/Alert.jsx'
import { Button } from '../components/Button.jsx'
import { Skeleton } from '../components/Skeleton.jsx'
import { StatusBadge } from '../components/StatusBadge.jsx'
import { JourneyHeader } from './BookPage.jsx'
import styles from './Booking.module.css'

const GENDER = { M: 'Male', F: 'Female', T: 'Transgender' }
const CLASS_NAMES = Object.fromEntries(TRAVEL_CLASSES)

function useCountdown(instant) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    if (!instant) return undefined
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [instant])
  return instant ? secondsUntil(instant, now) : null
}

export function PassengerTable({ passengers, showPersonal = true }) {
  return (
    <div className={styles.tableWrap}>
      <table className={styles.table}>
        <thead>
          <tr>
            <th scope="col">#</th>
            {showPersonal && <th scope="col">Name</th>}
            {showPersonal && <th scope="col">Age</th>}
            {showPersonal && <th scope="col">Gender</th>}
            <th scope="col">Status</th>
            <th scope="col">Coach / Berth</th>
          </tr>
        </thead>
        <tbody>
          {passengers.map((p) => (
            <tr key={p.number}>
              <td className="num">{p.number}</td>
              {showPersonal && <td className={styles.strong}>{p.name}</td>}
              {showPersonal && <td className="num">{p.age}</td>}
              {showPersonal && <td>{GENDER[p.gender] ?? p.gender}</td>}
              <td className={p.status === 'CNF' ? styles.cnf : styles.muted}>{p.status}</td>
              <td className="num">{berthLabel(p)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function PaymentPanel({ booking }) {
  const queryClient = useQueryClient()
  const seconds = useCountdown(booking.holdExpiresAt)
  const expired = seconds === 0

  const refresh = (data) => {
    queryClient.setQueryData(['booking', booking.pnr], data)
    queryClient.invalidateQueries({ queryKey: ['bookings'] })
    queryClient.invalidateQueries({ queryKey: ['availability'] })
  }
  const pay = useMutation({
    mutationFn: () => api(`/api/bookings/${booking.pnr}/confirm`, { method: 'POST', auth: true }),
    onSuccess: refresh,
    onError: (error) => {
      if (error instanceof ApiError && error.status === 409) queryClient.invalidateQueries({ queryKey: ['booking', booking.pnr] })
    },
  })
  const release = useMutation({
    mutationFn: () => api(`/api/bookings/${booking.pnr}/release`, { method: 'POST', auth: true }),
    onSuccess: refresh,
  })

  return (
    <section className={`${styles.panel} ${styles.sticky}`} aria-labelledby="pay-heading">
      <h2 id="pay-heading" className={styles.panelTitle}>
        Payment
      </h2>
      <div className={styles.hold} role="timer" aria-live="off">
        <span>Seats held for</span>
        <span className={`${styles.countdown} num ${seconds !== null && seconds < 120 ? styles.countdownLow : ''}`}>{expired ? 'Expired' : formatCountdown(seconds ?? 0)}</span>
      </div>
      <FareList fare={booking.fare} quota={booking.quota} />
      <div className={styles.panelBody}>
        {pay.isError && <Alert tone="error" title="Payment didn't go through">{pay.error.message}</Alert>}
        {release.isError && <Alert tone="error">{release.error.message}</Alert>}
        <Button block loading={pay.isPending} disabled={expired || release.isPending} onClick={() => pay.mutate()}>
          Pay {formatFare(booking.fare.total)}
        </Button>
        <Button block variant="ghost" loading={release.isPending} disabled={pay.isPending} onClick={() => release.mutate()}>
          Cancel and release seats
        </Button>
        <p className={styles.muted}>Test mode: payment is simulated and no money is charged.</p>
      </div>
    </section>
  )
}

function FareList({ fare, quota }) {
  return (
    <dl className={styles.fareList}>
      <div>
        <dt>Base fare × {fare.passengers}</dt>
        <dd className="num">{formatFare(fare.baseFare * fare.passengers)}</dd>
      </div>
      {fare.tatkalCharge > 0 && (
        <div>
          <dt>{QUOTAS[quota]} charge × {fare.passengers}</dt>
          <dd className="num">{formatFare(fare.tatkalCharge * fare.passengers)}</dd>
        </div>
      )}
      <div className={styles.fareTotal}>
        <dt>Total</dt>
        <dd className="num">{formatFare(fare.total)}</dd>
      </div>
    </dl>
  )
}

function StatusBanner({ booking }) {
  switch (booking.status) {
    case 'CONFIRMED':
      return (
        <Alert tone="success" title="Booking confirmed">
          Your e-ticket is below. Carry a photo ID for every passenger.
        </Alert>
      )
    case 'EXPIRED':
      return (
        <Alert tone="warning" title="The hold on these seats ended before payment.">
          The seats have gone back on sale. <Link to="/">Search again</Link> to book.
        </Alert>
      )
    case 'RELEASED':
      return <Alert tone="info" title="You cancelled this booking before paying. Nothing was charged." />
    default:
      return null
  }
}

export function BookingPage() {
  const { pnr } = useParams()
  const { data: booking, isPending, isError, error } = useQuery({
    queryKey: ['booking', pnr],
    queryFn: ({ signal }) => api(`/api/bookings/${pnr}`, { auth: true, signal }),
  })

  if (isPending) {
    return (
      <div className={`container ${styles.page}`} aria-busy="true">
        <Skeleton height={28} width={260} />
        <div className={styles.panel}>
          <div className={styles.panelBody}>
            <Skeleton height={16} width="50%" />
            <Skeleton height={16} width="70%" />
          </div>
        </div>
      </div>
    )
  }
  if (isError) {
    return (
      <div className={`container ${styles.page}`}>
        <Alert tone="error" title={error.status === 404 ? 'Booking not found' : "Couldn't load this booking"}>
          {error.message} <Link to="/bookings">Your bookings</Link>
        </Alert>
      </div>
    )
  }

  const pending = booking.status === 'PENDING_PAYMENT'
  return (
    <div className={`container ${styles.page}`}>
      <nav className={styles.breadcrumb} aria-label="Breadcrumb">
        <Link to="/bookings">Your bookings</Link>
        <span aria-hidden="true">/</span>
        <span aria-current="page">PNR {booking.pnr}</span>
      </nav>
      <div className={styles.titleRow}>
        <h1 className={styles.title}>{pending ? 'Review and pay' : 'E-ticket'}</h1>
        <StatusBadge status={booking.status} />
      </div>

      <div className={styles.layout}>
        <div className={styles.mainColumn}>
          <StatusBanner booking={booking} />

          <section className={styles.ticketHead} aria-label="PNR">
            <div>
              <span className={styles.label}>PNR</span>
              <span className={`${styles.pnr} num`}>{booking.pnr}</span>
            </div>
            <div>
              <span className={styles.label}>Booked</span>
              <span className="num">{formatIstInstant(booking.bookedAt)}</span>
            </div>
            <div>
              <span className={styles.label}>Distance</span>
              <span className="num">{booking.distanceKm} km</span>
            </div>
          </section>

          <JourneyHeader
            number={booking.trainNumber}
            name={booking.trainName}
            from={booking.from}
            to={booking.to}
            departure={booking.departure}
            arrival={booking.arrival}
            travelClass={booking.class}
            className={CLASS_NAMES[booking.class] ?? booking.class}
            quotaName={QUOTAS[booking.quota]}
          />

          <section className={styles.panel} aria-labelledby="pax-heading">
            <h2 id="pax-heading" className={styles.panelTitle}>
              Passengers
            </h2>
            <PassengerTable passengers={booking.passengers} />
          </section>
        </div>

        <aside className={styles.sideColumn}>
          {pending ? (
            <PaymentPanel booking={booking} />
          ) : (
            <section className={`${styles.panel} ${styles.sticky}`} aria-labelledby="fare-heading">
              <h2 id="fare-heading" className={styles.panelTitle}>
                {booking.status === 'CONFIRMED' ? 'Fare paid' : 'Fare'}
              </h2>
              <FareList fare={booking.fare} quota={booking.quota} />
              {booking.status === 'CONFIRMED' && (
                <div className={`${styles.panelBody} ${styles.noPrint}`}>
                  <Button variant="secondary" block onClick={() => window.print()}>
                    Print ticket
                  </Button>
                </div>
              )}
            </section>
          )}
        </aside>
      </div>
    </div>
  )
}

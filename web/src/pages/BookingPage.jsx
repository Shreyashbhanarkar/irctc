import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError } from '../lib/api.js'
import { useAuth } from '../lib/auth.jsx'
import { CheckoutDismissed, openCheckout } from '../lib/razorpay.js'
import { formatFare } from '../lib/format.js'
import { TRAVEL_CLASSES } from '../lib/classes.js'
import { berthLabel, formatCountdown, formatIstInstant, isActivePassenger, QUOTAS, secondsUntil, statusLabel, ticketStatus } from '../lib/booking.js'
import { Alert } from '../components/Alert.jsx'
import { Button } from '../components/Button.jsx'
import { Skeleton } from '../components/Skeleton.jsx'
import { StatusBadge } from '../components/StatusBadge.jsx'
import { JourneyHeader } from './BookPage.jsx'
import styles from './Booking.module.css'
import { usePageTitle } from '../components/usePageTitle.js'

const GENDER = { M: 'Male', F: 'Female', T: 'Transgender' }
const STATUS_TONE = { CNF: styles.cnf, RAC: styles.waiting, WL: styles.waiting }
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
      <table className={`${styles.table} ${styles.stacked}`}>
        <thead>
          <tr>
            <th scope="col">#</th>
            {showPersonal && <th scope="col">Name</th>}
            {showPersonal && <th scope="col">Age</th>}
            {showPersonal && <th scope="col">Gender</th>}
            <th scope="col">Booked as</th>
            <th scope="col">Status now</th>
            <th scope="col">Coach / Berth</th>
          </tr>
        </thead>
        <tbody>
          {passengers.map((p) => (
            <tr key={p.number}>
              <td className="num" data-label="Passenger">{p.number}</td>
              {showPersonal && <td className={styles.strong} data-label="Name">{p.name}</td>}
              {showPersonal && <td className="num" data-label="Age">{p.age}</td>}
              {showPersonal && <td data-label="Gender">{GENDER[p.gender] ?? p.gender}</td>}
              <td className={`num ${styles.muted}`} data-label="Booked as">{statusLabel(p.bookedStatus, p.bookedPosition)}</td>
              <td className={`num ${STATUS_TONE[p.status] ?? styles.muted}`} data-label="Status now">{statusLabel(p.status, p.position)}</td>
              <td className="num" data-label="Coach / Berth">{berthLabel(p)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function PaymentPanel({ booking, payment }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const seconds = useCountdown(booking.holdExpiresAt)
  const expired = seconds === 0
  const confirming = payment?.status === 'SUCCEEDED'

  const { user } = useAuth()
  const pay = useMutation({
    mutationFn: async () => {
      const started = await api('/api/payments', { method: 'POST', auth: true, body: { pnr: booking.pnr } })
      if (started.provider !== 'razorpay') return started.checkoutUrl
      // Razorpay Checkout opens over this page; its signed result is verified server-side.
      const result = await openCheckout(started, {
        description: `${booking.trainNumber} ${booking.from.code} → ${booking.to.code}`,
        mobile: user?.mobile,
      })
      await api(`/api/payments/${started.id}/razorpay/verify`, { method: 'POST', auth: true, body: result })
      return `/bookings/${booking.pnr}?payment=${started.id}`
    },
    onSuccess: (next) => navigate(next, { replace: true }),
    onError: (error) => {
      if (error instanceof ApiError && error.status === 409) queryClient.invalidateQueries({ queryKey: ['booking', booking.pnr] })
    },
  })
  const release = useMutation({
    mutationFn: () => api(`/api/bookings/${booking.pnr}/release`, { method: 'POST', auth: true }),
    onSuccess: (data) => {
      queryClient.setQueryData(['booking', booking.pnr], data)
      queryClient.invalidateQueries({ queryKey: ['bookings'] })
      queryClient.invalidateQueries({ queryKey: ['availability'] })
    },
  })

  return (
    <section className={`${styles.panel} ${styles.sticky}`} aria-labelledby="pay-heading">
      <h2 id="pay-heading" className={styles.panelTitle}>
        Payment
      </h2>
      {!confirming && (
        <div className={styles.hold} role="timer" aria-live="off">
          <span>{booking.passengers.some((p) => p.status === 'HELD' || p.status === 'RAC') ? 'Seats held for' : 'Pay within'}</span>
          <span className={`${styles.countdown} num ${seconds !== null && seconds < 120 ? styles.countdownLow : ''}`}>{expired ? 'Expired' : formatCountdown(seconds ?? 0)}</span>
        </div>
      )}
      <FareList fare={booking.fare} quota={booking.quota} />
      <div className={styles.panelBody}>
        {confirming ? (
          <p className={styles.confirming} role="status">
            <span className={styles.spinner} aria-hidden="true" />
            Payment received. Confirming your berths…
          </p>
        ) : (
          <>
            {pay.isError && !(pay.error instanceof CheckoutDismissed) && (
              <Alert tone="error" title="Payment didn't go through">{pay.error.message}</Alert>
            )}
            {release.isError && <Alert tone="error">{release.error.message}</Alert>}
            <Button block loading={pay.isPending} disabled={expired || release.isPending} onClick={() => pay.mutate()}>
              Pay {formatFare(booking.fare.total)}
            </Button>
            <Button block variant="ghost" loading={release.isPending} disabled={pay.isPending} onClick={() => release.mutate()}>
              Cancel and release seats
            </Button>
            <p className={styles.muted}>Pay securely with UPI, cards or net banking. Payments are processed by Razorpay.</p>
          </>
        )}
      </div>
    </section>
  )
}

function CancelPanel({ booking }) {
  const queryClient = useQueryClient()
  const active = booking.passengers.filter(isActivePassenger)
  const [open, setOpen] = useState(false)
  const [chosen, setChosen] = useState(() => active.map((p) => p.number))

  const selection = [...chosen].sort((a, b) => a - b)
  const quote = useQuery({
    queryKey: ['cancellation', booking.pnr, selection],
    queryFn: ({ signal }) =>
      api(`/api/bookings/${booking.pnr}/cancellation?${selection.map((n) => `passengers=${n}`).join('&')}`, { auth: true, signal }),
    enabled: open && selection.length > 0,
    retry: false,
  })
  const cancel = useMutation({
    mutationFn: () => api(`/api/bookings/${booking.pnr}/cancel`, { method: 'POST', auth: true, body: { passengers: selection } }),
    onSuccess: (data) => {
      queryClient.setQueryData(['booking', booking.pnr], data)
      queryClient.invalidateQueries({ queryKey: ['bookings'] })
      queryClient.invalidateQueries({ queryKey: ['availability'] })
      setOpen(false)
    },
  })

  if (active.length === 0) return null
  if (!open) {
    return (
      <div className={`${styles.panelBody} ${styles.noPrint}`}>
        <Button variant="ghost" block onClick={() => { setChosen(active.map((p) => p.number)); setOpen(true) }}>
          Cancel ticket
        </Button>
      </div>
    )
  }

  const toggle = (number) => setChosen((list) => (list.includes(number) ? list.filter((n) => n !== number) : [...list, number]))
  return (
    <div className={`${styles.panelBody} ${styles.noPrint}`}>
      <fieldset className={styles.cancelChoice}>
        <legend className={styles.label}>Passengers to cancel</legend>
        {active.map((p) => (
          <label key={p.number} className={styles.checkboxRow}>
            <input type="checkbox" checked={chosen.includes(p.number)} onChange={() => toggle(p.number)} />
            <span>
              {p.number}. {p.name} <span className={styles.muted}>({statusLabel(p.status, p.position)})</span>
            </span>
          </label>
        ))}
      </fieldset>

      {selection.length > 0 && quote.isPending && <p className={styles.muted}>Working out the refund…</p>}
      {quote.isError && <Alert tone="error" title="Can't cancel these passengers">{quote.error.message}</Alert>}
      {quote.data && (
        <dl className={styles.fareList}>
          <div>
            <dt>Fare paid</dt>
            <dd className="num">{formatFare(quote.data.fare)}</dd>
          </div>
          <div>
            <dt>Cancellation charges</dt>
            <dd className="num">− {formatFare(quote.data.charge)}</dd>
          </div>
          <div className={styles.fareTotal}>
            <dt>Refund</dt>
            <dd className="num">{formatFare(quote.data.refund)}</dd>
          </div>
        </dl>
      )}
      {cancel.isError && <Alert tone="error" title="Cancellation failed">{cancel.error.message}</Alert>}
      <Button
        variant="danger"
        block
        loading={cancel.isPending}
        disabled={selection.length === 0 || !quote.data}
        onClick={() => cancel.mutate()}
      >
        {selection.length === active.length ? 'Cancel whole ticket' : `Cancel ${selection.length} passenger${selection.length === 1 ? '' : 's'}`}
      </Button>
      <Button variant="ghost" block disabled={cancel.isPending} onClick={() => setOpen(false)}>
        Keep ticket
      </Button>
    </div>
  )
}

function Cancellations({ cancellations }) {
  if (!cancellations?.length) return null
  return (
    <section className={styles.panel} aria-labelledby="cancellations-heading">
      <h2 id="cancellations-heading" className={styles.panelTitle}>
        Cancellations
      </h2>
      <div className={styles.tableWrap}>
        <table className={styles.table}>
          <thead>
            <tr>
              <th scope="col">When</th>
              <th scope="col">Passengers</th>
              <th scope="col">Reason</th>
              <th scope="col" className={styles.right}>Charges</th>
              <th scope="col" className={styles.right}>Refund</th>
            </tr>
          </thead>
          <tbody>
            {cancellations.map((c) => (
              <tr key={c.id}>
                <td className="num">{formatIstInstant(c.cancelledAt)}</td>
                <td className="num">{c.passengers.join(', ')}</td>
                <td>{c.reason}</td>
                <td className={`num ${styles.right}`}>{formatFare(c.charge)}</td>
                <td className={`num ${styles.right}`}>{formatFare(c.refund)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}

function FareList({ fare, quota, refunded = 0 }) {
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
      {refunded > 0 && (
        <div>
          <dt>Refunded</dt>
          <dd className="num">− {formatFare(refunded)}</dd>
        </div>
      )}
    </dl>
  )
}

function PaymentBanner({ booking, payment }) {
  if (!payment) return null
  if (payment.status === 'FAILED' && booking.status === 'PENDING_PAYMENT') {
    return (
      <Alert tone="error" title="Payment didn't go through">
        {payment.failureReason} Your seats are still held, so you can try again.
      </Alert>
    )
  }
  if (payment.status === 'REFUNDED') {
    return (
      <Alert tone="warning" title={`We've refunded ${formatFare(payment.amount)}`}>
        The payment reached us after the hold on these seats had ended, so it has gone back to your original payment method.
        A confirmation is on its way by email.
      </Alert>
    )
  }
  if (payment.status === 'SUCCEEDED' && booking.status !== 'PENDING_PAYMENT' && booking.status !== 'CONFIRMED') {
    return (
      <Alert tone="warning" title="Your payment is being refunded">
        It arrived after the hold on these seats had ended. The full amount goes back to your original payment method.
      </Alert>
    )
  }
  return null
}

function StatusBanner({ booking }) {
  const waiting = booking.passengers.filter((p) => p.status === 'RAC' || p.status === 'WL')
  switch (booking.status) {
    case 'CONFIRMED':
      if (waiting.length > 0) {
        return (
          <Alert tone="warning" title="Ticket booked, not every passenger has a berth yet">
            RAC passengers travel sharing a side-lower berth. Waitlisted passengers move up as others cancel, and we email you when they
            do. Anyone still waitlisted when the chart is prepared, 4 hours before departure, is cancelled and refunded in full.
          </Alert>
        )
      }
      return (
        <Alert tone="success" title="Booking confirmed">
          Your e-ticket is below. Carry a photo ID for every passenger.
        </Alert>
      )
    case 'CANCELLED':
      return (
        <Alert tone="info" title="This ticket has been cancelled">
          {booking.refundedAmount > 0
            ? `${formatFare(booking.refundedAmount)} is being refunded to your original payment method.`
            : 'No refund was due under the cancellation rules.'}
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
  const [search] = useSearchParams()
  const paymentId = search.get('payment')
  usePageTitle(`PNR ${pnr}`)
  const queryClient = useQueryClient()

  // Back from the provider: the outcome arrives by webhook and event, so poll
  // the payment and the booking until both have settled.
  const payment = useQuery({
    queryKey: ['payment', paymentId],
    queryFn: ({ signal }) => api(`/api/payments/${paymentId}`, { auth: true, signal }),
    enabled: Boolean(paymentId),
    refetchInterval: (query) => (['CREATED', 'SUCCEEDED'].includes(query.state.data?.status) ? 1500 : false),
  })
  const { data: booking, isPending, isError, error } = useQuery({
    queryKey: ['booking', pnr],
    queryFn: ({ signal }) => api(`/api/bookings/${pnr}`, { auth: true, signal }),
    refetchInterval: (query) =>
      payment.data?.status === 'SUCCEEDED' && query.state.data?.status === 'PENDING_PAYMENT' ? 1500 : false,
  })

  const settled = booking && booking.status !== 'PENDING_PAYMENT'
  useEffect(() => {
    if (settled) {
      queryClient.invalidateQueries({ queryKey: ['bookings'] })
      queryClient.invalidateQueries({ queryKey: ['availability'] })
    }
  }, [settled, queryClient])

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
        <StatusBadge status={ticketStatus(booking)} />
      </div>

      <div className={styles.layout}>
        <div className={styles.mainColumn}>
          <PaymentBanner booking={booking} payment={payment.data} />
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

          <Cancellations cancellations={booking.cancellations} />
        </div>

        <aside className={styles.sideColumn}>
          {pending ? (
            <PaymentPanel booking={booking} payment={payment.data} />
          ) : (
            <section className={`${styles.panel} ${styles.sticky}`} aria-labelledby="fare-heading">
              <h2 id="fare-heading" className={styles.panelTitle}>
                {booking.status === 'CONFIRMED' || booking.status === 'CANCELLED' ? 'Fare paid' : 'Fare'}
              </h2>
              <FareList fare={booking.fare} quota={booking.quota} refunded={booking.refundedAmount} />
              {booking.status === 'CONFIRMED' && (
                <>
                  <div className={`${styles.panelBody} ${styles.noPrint}`}>
                    <Button variant="secondary" block onClick={() => window.print()}>
                      Print ticket
                    </Button>
                  </div>
                  <CancelPanel key={booking.passengers.map((p) => p.status).join()} booking={booking} />
                </>
              )}
            </section>
          )}
        </aside>
      </div>
    </div>
  )
}

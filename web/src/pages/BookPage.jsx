import { useState } from 'react'
import { Link, Navigate, useLocation, useNavigate, useSearchParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError, query } from '../lib/api.js'
import { useAuth } from '../lib/auth.jsx'
import { formatDuration, formatFare, formatShortDate, formatTime } from '../lib/format.js'
import { berthOptions, GENDERS, isBookable, isSeatClass, MAX_PASSENGERS, newIdempotencyKey, quotaStatus, splitFieldErrors } from '../lib/booking.js'
import { Alert } from '../components/Alert.jsx'
import { Button } from '../components/Button.jsx'
import { Field, SelectInput, TextInput } from '../components/Field.jsx'
import { Skeleton } from '../components/Skeleton.jsx'
import styles from './Booking.module.css'
import { usePageTitle } from '../components/usePageTitle.js'
import { admissionHeaders, clearPass, currentPass, queuePath } from '../lib/admission.js'

const emptyPassenger = () => ({ name: '', age: '', gender: '', berthPreference: '' })

export function JourneyHeader({ number, name, from, to, departure, arrival, travelClass, className, quotaName }) {
  const minutes = Math.round((new Date(`${arrival}Z`) - new Date(`${departure}Z`)) / 60_000)
  return (
    <section className={styles.journey} aria-label="Journey">
      <div className={styles.journeyTrain}>
        <span className={`${styles.trainNumber} num`}>{number}</span>
        <span className={styles.trainName}>{name}</span>
      </div>
      <div className={styles.journeyRoute}>
        <div>
          <span className={`${styles.journeyTime} num`}>{formatTime(departure)}</span>
          <span className={styles.journeyStation}>
            <strong>{from.code}</strong> {from.name}
          </span>
          <span className={styles.journeyDate}>{formatShortDate(departure)}</span>
        </div>
        <span className={`${styles.journeyDuration} num`}>{formatDuration(minutes)}</span>
        <div className={styles.alignEnd}>
          <span className={`${styles.journeyTime} num`}>{formatTime(arrival)}</span>
          <span className={styles.journeyStation}>
            <strong>{to.code}</strong> {to.name}
          </span>
          <span className={styles.journeyDate}>{formatShortDate(arrival)}</span>
        </div>
      </div>
      <dl className={styles.journeyMeta}>
        <div>
          <dt>Class</dt>
          <dd>
            {className} ({travelClass})
          </dd>
        </div>
        {quotaName && (
          <div>
            <dt>Quota</dt>
            <dd>{quotaName}</dd>
          </div>
        )}
      </dl>
    </section>
  )
}

function PassengerRow({ index, passenger, errors = {}, travelClass, onChange, onRemove }) {
  const berths = berthOptions(travelClass)
  const set = (field) => (event) => onChange({ ...passenger, [field]: event.target.value })
  return (
    <fieldset className={styles.passenger}>
      <legend className={styles.passengerLegend}>
        Passenger {index + 1}
        {onRemove && (
          <button type="button" className={styles.removeButton} onClick={onRemove} aria-label={`Remove passenger ${index + 1}`}>
            Remove
          </button>
        )}
      </legend>
      <div className={styles.passengerGrid}>
        <Field label="Full name" error={errors.name} className={styles.nameField}>
          {(props) => <TextInput {...props} value={passenger.name} onChange={set('name')} autoComplete="off" maxLength={50} placeholder="As on ID proof" />}
        </Field>
        <Field label="Age" error={errors.age}>
          {(props) => (
            <TextInput {...props} value={passenger.age} onChange={(e) => onChange({ ...passenger, age: e.target.value.replace(/\D/g, '').slice(0, 3) })} inputMode="numeric" />
          )}
        </Field>
        <Field label="Gender" error={errors.gender}>
          {(props) => (
            <SelectInput {...props} value={passenger.gender} onChange={set('gender')}>
              <option value="">Select</option>
              {GENDERS.map((g) => (
                <option key={g.code} value={g.code}>
                  {g.name}
                </option>
              ))}
            </SelectInput>
          )}
        </Field>
        <Field label={isSeatClass(travelClass) ? 'Seat preference' : 'Berth preference'} error={errors.berthPreference}>
          {(props) => (
            <SelectInput {...props} value={passenger.berthPreference} onChange={set('berthPreference')}>
              <option value="">No preference</option>
              {berths.map((b) => (
                <option key={b.code} value={b.code}>
                  {b.name}
                </option>
              ))}
            </SelectInput>
          )}
        </Field>
      </div>
    </fieldset>
  )
}

function BookingForm({ params, availability }) {
  const { user } = useAuth()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const openQuotas = availability.quotas.filter((q) => q.open)
  const [quotaCode, setQuotaCode] = useState(openQuotas.some((q) => q.code === params.quota) ? params.quota : (openQuotas[0]?.code ?? 'GN'))
  const [passengers, setPassengers] = useState(() => [{ ...emptyPassenger(), name: user?.fullName ?? '' }])
  const [idempotencyKey, setIdempotencyKey] = useState(newIdempotencyKey)
  const [onlyIfConfirmed, setOnlyIfConfirmed] = useState(false)

  const quota = availability.quotas.find((q) => q.code === quotaCode)
  const limit = MAX_PASSENGERS[quotaCode] ?? 6
  const max = onlyIfConfirmed ? Math.min(limit, Math.max(quota?.available ?? 0, 1)) : limit
  const short = quota ? passengers.length - quota.available : 0

  const location = useLocation()
  const booking = useMutation({
    mutationFn: (body) =>
      api('/api/bookings', { method: 'POST', body, auth: true, headers: { 'Idempotency-Key': idempotencyKey, ...admissionHeaders() } }),
    onSuccess: (result) => {
      queryClient.invalidateQueries({ queryKey: ['availability'] })
      queryClient.invalidateQueries({ queryKey: ['bookings'] })
      navigate(`/bookings/${result.pnr}`)
    },
    onError: (error) => {
      if (error instanceof ApiError && error.code === 'admission_required') {
        // The window opened (or the pass ran out) while the form was open.
        clearPass()
        navigate(queuePath(location.pathname + location.search))
      }
      if (error instanceof ApiError && error.code === 'idempotency_key_reused') setIdempotencyKey(newIdempotencyKey())
      if (error instanceof ApiError && ['not_available', 'waitlist_full'].includes(error.code)) queryClient.invalidateQueries({ queryKey: ['availability'] })
    },
  })

  const errors = booking.error instanceof ApiError ? splitFieldErrors(booking.error.fieldErrors) : { form: {}, passengers: [] }
  const hasFieldErrors = errors.passengers.some(Boolean) || Object.keys(errors.form).length > 0
  const fare = quota?.fare ?? 0

  function submit(event) {
    event.preventDefault()
    booking.mutate({
      train: params.train,
      date: params.date,
      from: params.from,
      to: params.to,
      class: params.class,
      quota: quotaCode,
      onlyIfConfirmed,
      passengers: passengers.map((p) => ({
        name: p.name.trim(),
        age: p.age === '' ? 0 : Number(p.age),
        gender: p.gender,
        berthPreference: p.berthPreference || null,
      })),
    })
  }

  return (
    <form className={styles.layout} onSubmit={submit} noValidate>
      <div className={styles.mainColumn}>
        <JourneyHeader
          number={availability.trainNumber}
          name={availability.trainName}
          from={availability.from}
          to={availability.to}
          departure={availability.departure}
          arrival={availability.arrival}
          travelClass={availability.class}
          className={availability.className}
        />

        <section className={styles.panel} aria-labelledby="passengers-heading">
          <div className={styles.panelHeader}>
            <h2 id="passengers-heading" className={styles.panelTitle}>
              Passengers
            </h2>
            <Field label="Quota" className={styles.quotaField}>
              {(props) => (
                <SelectInput {...props} value={quotaCode} onChange={(e) => setQuotaCode(e.target.value)}>
                  {openQuotas.map((q) => (
                    <option key={q.code} value={q.code} disabled={!isBookable(q)}>
                      {q.name} ({quotaStatus(q).short})
                    </option>
                  ))}
                </SelectInput>
              )}
            </Field>
          </div>

          <div className={styles.passengers}>
            {passengers.map((passenger, index) => (
              <PassengerRow
                key={index}
                index={index}
                passenger={passenger}
                errors={errors.passengers[index]}
                travelClass={availability.class}
                onChange={(next) => setPassengers((list) => list.map((p, i) => (i === index ? next : p)))}
                onRemove={passengers.length > 1 ? () => setPassengers((list) => list.filter((_, i) => i !== index)) : null}
              />
            ))}
          </div>

          <div className={styles.panelFooter}>
            <Button type="button" variant="secondary" size="sm" disabled={passengers.length >= max} onClick={() => setPassengers((list) => [...list, emptyPassenger()])}>
              Add passenger
            </Button>
            <span className={styles.muted}>
              Up to {MAX_PASSENGERS[quotaCode]} per booking{quotaCode === 'SS' ? ' · women 58+, men 60+' : quotaCode === 'LD' ? ' · female passengers only' : ''}. Children under 5 travel without a ticket.
            </span>
          </div>
        </section>
      </div>

      <aside className={styles.sideColumn} aria-labelledby="fare-heading">
        <section className={`${styles.panel} ${styles.sticky}`}>
          <h2 id="fare-heading" className={styles.panelTitle}>
            Fare summary
          </h2>
          <dl className={styles.fareList}>
            <div>
              <dt>
                {quota?.name ?? 'Fare'} fare × {passengers.length}
              </dt>
              <dd className="num">{formatFare(fare * passengers.length)}</dd>
            </div>
            <div className={styles.fareTotal}>
              <dt>Total</dt>
              <dd className="num">{formatFare(fare * passengers.length)}</dd>
            </div>
          </dl>
          <div className={styles.panelBody}>
            {short > 0 && !onlyIfConfirmed && (
              <Alert tone="warning" title={quota.available === 0 ? 'No confirmed berths left' : `Only ${quota.available} confirmed berth${quota.available === 1 ? '' : 's'} left`}>
                {quotaCode === 'GN' ? 'The rest get RAC (a shared side berth) or a waitlist number.' : 'The rest join the waiting list.'} Anyone still waitlisted when the chart is prepared is refunded in full.
              </Alert>
            )}
            <label className={styles.checkboxRow}>
              <input type="checkbox" checked={onlyIfConfirmed} onChange={(e) => setOnlyIfConfirmed(e.target.checked)} />
              <span>Book only if every passenger gets a confirmed berth</span>
            </label>
            {booking.isError && !hasFieldErrors && <Alert tone="error" title="Couldn't hold your seats">{booking.error.message}</Alert>}
            {booking.isError && hasFieldErrors && <Alert tone="error" title="Check the passenger details." />}
            <Button type="submit" block loading={booking.isPending}>
              Continue to payment
            </Button>
            <p className={styles.muted}>Seats are held for 10 minutes while you pay.</p>
          </div>
        </section>
      </aside>
    </form>
  )
}

export function BookPage() {
  const [search] = useSearchParams()
  const params = Object.fromEntries(['train', 'date', 'from', 'to', 'class', 'quota'].map((k) => [k, search.get(k) ?? '']))
  const lookup = { train: params.train, date: params.date, from: params.from, to: params.to, class: params.class }
  usePageTitle('Passenger details')
  const location = useLocation()

  // During a Tatkal window the form is reached through the waiting room.
  const room = useQuery({
    queryKey: ['queue-room'],
    queryFn: ({ signal }) => api('/api/queue', { signal }),
    staleTime: 15_000,
  })

  const { data, isPending, isError, error } = useQuery({
    queryKey: ['availability', lookup],
    queryFn: ({ signal }) => api(`/api/availability${query(lookup)}`, { signal }),
    staleTime: 30_000,
    enabled: Boolean(params.train && params.date && params.from && params.to && params.class),
  })

  if (room.data?.active && !currentPass()) {
    return <Navigate to={queuePath(location.pathname + location.search)} replace />
  }

  return (
    <div className={`container ${styles.page}`}>
      <nav className={styles.breadcrumb} aria-label="Breadcrumb">
        <Link to={`/trains${query({ from: params.from, to: params.to, date: params.date })}`}>Search results</Link>
        <span aria-hidden="true">/</span>
        <span aria-current="page">Passenger details</span>
      </nav>
      <h1 className={styles.title}>Passenger details</h1>

      {!params.train ? (
        <Alert tone="error" title="No train selected.">
          <Link to="/">Search for trains</Link> and choose a class to book.
        </Alert>
      ) : isError ? (
        <Alert tone="error" title="This journey can't be booked.">
          {error.message}
        </Alert>
      ) : isPending ? (
        <div className={styles.panel} aria-busy="true">
          <div className={styles.panelBody}>
            <Skeleton height={20} width="40%" />
            <Skeleton height={14} width="70%" />
            <Skeleton height={14} width="55%" />
          </div>
        </div>
      ) : (
        <BookingForm params={params} availability={data} />
      )}
    </div>
  )
}

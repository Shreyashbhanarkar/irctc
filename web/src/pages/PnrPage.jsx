import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { api } from '../lib/api.js'
import { formatShortDate, formatTime } from '../lib/format.js'
import { QUOTAS, ticketStatus } from '../lib/booking.js'
import { Alert } from '../components/Alert.jsx'
import { Button } from '../components/Button.jsx'
import { Field, TextInput } from '../components/Field.jsx'
import { StatusBadge } from '../components/StatusBadge.jsx'
import { PassengerTable } from './BookingPage.jsx'
import styles from './Booking.module.css'
import { usePageTitle } from '../components/usePageTitle.js'

export function PnrPage() {
  usePageTitle('PNR status')
  const [search, setSearch] = useSearchParams()
  const pnr = search.get('pnr') ?? ''
  const [input, setInput] = useState(pnr)
  const [inputError, setInputError] = useState(null)

  const { data, isFetching, isError, error } = useQuery({
    queryKey: ['pnr', pnr],
    queryFn: ({ signal }) => api(`/api/pnr/${pnr}`, { signal }),
    enabled: /^\d{10}$/.test(pnr),
    retry: false,
  })

  function submit(event) {
    event.preventDefault()
    if (!/^\d{10}$/.test(input)) {
      setInputError('A PNR is the 10-digit number on your ticket.')
      return
    }
    setInputError(null)
    setSearch({ pnr: input })
  }

  return (
    <div className={`container ${styles.page} ${styles.narrow}`}>
      <h1 className={styles.title}>PNR status</h1>
      <form className={`${styles.panel} ${styles.pnrForm}`} onSubmit={submit} noValidate>
        <Field label="PNR number" error={inputError} className={styles.pnrField}>
          {(props) => (
            <TextInput {...props} value={input} onChange={(e) => setInput(e.target.value.replace(/\D/g, '').slice(0, 10))} inputMode="numeric" autoComplete="off" placeholder="10-digit PNR" />
          )}
        </Field>
        <Button type="submit" loading={isFetching}>
          Check status
        </Button>
      </form>

      {isError && (
        <Alert tone="error" title={error.status === 404 ? 'PNR not found' : "Couldn't check this PNR"}>
          {error.message}
        </Alert>
      )}

      {data && (
        <section className={styles.panel} aria-labelledby="pnr-result">
          <div className={styles.panelHeader}>
            <h2 id="pnr-result" className={styles.panelTitle}>
              <span className="num">{data.trainNumber}</span> {data.trainName}
            </h2>
            <StatusBadge status={ticketStatus(data)} />
          </div>
          <dl className={styles.summaryGrid}>
            <div>
              <dt>From</dt>
              <dd>
                {data.from.name} ({data.from.code})
              </dd>
            </div>
            <div>
              <dt>To</dt>
              <dd>
                {data.to.name} ({data.to.code})
              </dd>
            </div>
            <div>
              <dt>Departs</dt>
              <dd className="num">
                {formatShortDate(data.departure)}, {formatTime(data.departure)}
              </dd>
            </div>
            <div>
              <dt>Class / Quota</dt>
              <dd>
                {data.class} · {QUOTAS[data.quota]}
              </dd>
            </div>
          </dl>
          <PassengerTable passengers={data.passengers} showPersonal={false} />
        </section>
      )}
    </div>
  )
}

import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { api } from '../lib/api.js'
import { formatFare, formatShortDate, formatTime } from '../lib/format.js'
import { Alert } from '../components/Alert.jsx'
import { Skeleton } from '../components/Skeleton.jsx'
import { StatusBadge } from '../components/StatusBadge.jsx'
import { ticketStatus } from '../lib/booking.js'
import styles from './Booking.module.css'
import { usePageTitle } from '../components/usePageTitle.js'

export function MyBookingsPage() {
  usePageTitle('Your bookings')
  const { data, isPending, isError, error } = useQuery({
    queryKey: ['bookings'],
    queryFn: ({ signal }) => api('/api/bookings', { auth: true, signal }),
  })

  return (
    <div className={`container ${styles.page}`}>
      <h1 className={styles.title}>Your bookings</h1>
      {isPending ? (
        <div className={styles.panel} aria-busy="true">
          <div className={styles.panelBody}>
            <Skeleton height={16} width="80%" />
            <Skeleton height={16} width="70%" />
            <Skeleton height={16} width="75%" />
          </div>
        </div>
      ) : isError ? (
        <Alert tone="error" title="Couldn't load your bookings.">
          {error.message}
        </Alert>
      ) : data.length === 0 ? (
        <div className={`${styles.panel} ${styles.empty}`}>
          <p className={styles.strong}>No bookings yet</p>
          <p className={styles.muted}>Tickets you book will show up here.</p>
          <Link to="/">Search for trains</Link>
        </div>
      ) : (
        <section className={styles.panel}>
          <div className={styles.tableWrap}>
            <table className={`${styles.table} ${styles.bookingsTable}`}>
              <caption className="visually-hidden">Your bookings, newest first</caption>
              <thead>
                <tr>
                  <th scope="col">PNR</th>
                  <th scope="col">Status</th>
                  <th scope="col">Train</th>
                  <th scope="col">Journey</th>
                  <th scope="col">Departs</th>
                  <th scope="col">Class</th>
                  <th scope="col" className={styles.right}>Passengers</th>
                  <th scope="col" className={styles.right}>Fare</th>
                </tr>
              </thead>
              <tbody>
                {data.map((b) => (
                  <tr key={b.pnr}>
                    <td>
                      <Link to={`/bookings/${b.pnr}`} className="num">
                        {b.pnr}
                      </Link>
                    </td>
                    <td>
                      <StatusBadge status={ticketStatus(b)} />
                    </td>
                    <td>
                      <span className={`${styles.strong} num`}>{b.trainNumber}</span> <span className={`${styles.muted} ${styles.trainNameCell}`}>{b.trainName}</span>
                    </td>
                    <td>
                      <span className={styles.strong}>{b.from.code}</span> → <span className={styles.strong}>{b.to.code}</span>
                    </td>
                    <td className="num">
                      {formatShortDate(b.departure)}, {formatTime(b.departure)}
                    </td>
                    <td>{b.class}</td>
                    <td className={`num ${styles.right}`}>{b.passengers.length}</td>
                    <td className={`num ${styles.right}`}>{formatFare(b.fare.total)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}
    </div>
  )
}

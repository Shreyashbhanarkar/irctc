import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { api, query } from '../lib/api.js'
import { formatFare } from '../lib/format.js'
import { formatIstInstant, isBookable, quotaStatus } from '../lib/booking.js'
import { Alert } from '../components/Alert.jsx'
import { Skeleton } from '../components/Skeleton.jsx'
import styles from './Availability.module.css'

function Status({ quota }) {
  if (!quota.open) return <span className={styles.closed}>Opens {formatIstInstant(quota.opensAt)}</span>
  const { text, tone } = quotaStatus(quota)
  return <span className={`${styles[tone]} num`}>{text}</span>
}

/** Seats left per quota for one class of one train, with a Book action per quota. */
export function Availability({ train, date, from, to, travelClass }) {
  const params = { train, date, from, to, class: travelClass }
  const { data, isPending, isError, error, refetch } = useQuery({
    queryKey: ['availability', params],
    queryFn: ({ signal }) => api(`/api/availability${query(params)}`, { signal }),
    staleTime: 30_000,
  })

  if (isPending) {
    return (
      <div className={styles.panel} aria-busy="true">
        <Skeleton height={14} width="55%" />
        <Skeleton height={14} width="45%" />
      </div>
    )
  }
  if (isError) {
    return (
      <div className={styles.panel}>
        <Alert tone="error" title="Couldn't check availability." action={<button type="button" className={styles.retry} onClick={() => refetch()}>Retry</button>}>
          {error.message}
        </Alert>
      </div>
    )
  }

  return (
    <div className={styles.panel}>
      <table className={styles.table}>
        <caption className="visually-hidden">
          Availability in {data.className} on train {train}
        </caption>
        <thead>
          <tr>
            <th scope="col">Quota</th>
            <th scope="col">Status</th>
            <th scope="col" className={styles.right}>Fare / person</th>
            <th scope="col">
              <span className="visually-hidden">Action</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {data.quotas.map((quota) => (
            <tr key={quota.code}>
              <th scope="row" className={styles.quota}>{quota.name}</th>
              <td>
                <Status quota={quota} />
              </td>
              <td className={`num ${styles.right}`}>{formatFare(quota.fare)}</td>
              <td className={styles.action}>
                {isBookable(quota) ? (
                  <Link className={styles.book} to={`/book${query({ ...params, quota: quota.code })}`}>
                    Book
                  </Link>
                ) : null}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

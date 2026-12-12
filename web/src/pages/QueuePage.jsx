import { useEffect, useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { api } from '../lib/api.js'
import { formatTime } from '../lib/format.js'
import { formatWait, safeNext, savePass } from '../lib/admission.js'
import { Alert } from '../components/Alert.jsx'
import { Button } from '../components/Button.jsx'
import { Skeleton } from '../components/Skeleton.jsx'
import { usePageTitle } from '../components/usePageTitle.js'
import styles from './QueuePage.module.css'

const WINDOW_NAMES = {
  'tatkal-ac': 'Tatkal · AC classes',
  'tatkal-non-ac': 'Tatkal · Non-AC classes',
  'always-on': 'High demand',
}

const count = new Intl.NumberFormat('en-IN')

/** Status, joining first if needed. Joining is idempotent: a second join keeps the first place. */
async function fetchPlace({ signal }) {
  const me = await api('/api/queue/me', { auth: true, signal })
  return me.status === 'NOT_JOINED' ? api('/api/queue/join', { method: 'POST', auth: true, signal }) : me
}

export function QueuePage() {
  usePageTitle('Waiting room')
  const [search] = useSearchParams()
  const next = safeNext(search.get('next'))
  const navigate = useNavigate()
  // People ahead when we first saw the queue: the baseline for the progress bar.
  const [firstAhead, setFirstAhead] = useState(null)

  const place = useQuery({
    queryKey: ['queue-place'],
    queryFn: fetchPlace,
    refetchInterval: (query) => (query.state.data?.status === 'WAITING' ? query.state.data.pollAfterSeconds * 1000 : false),
    refetchIntervalInBackground: true,
    retry: 2,
    gcTime: 0,
  })

  const data = place.data
  useEffect(() => {
    if (data?.status === 'ADMITTED') {
      savePass(data.pass, data.passExpiresAt)
      navigate(next, { replace: true })
    } else if (data?.status === 'NOT_REQUIRED') {
      navigate(next, { replace: true })
    }
  }, [data, next, navigate])

  const waiting = data?.status === 'WAITING'
  if (waiting && firstAhead === null) setFirstAhead(data.ahead)
  const position = waiting ? data.ahead + 1 : null
  const progress = waiting && firstAhead > 0 ? Math.round(100 * (1 - data.ahead / firstAhead)) : 0
  // Judged at the time of the last response, which keeps rendering pure.
  const beforeOpening = waiting && new Date(data.opensAt).getTime() > place.dataUpdatedAt

  return (
    <div className={`container ${styles.page}`}>
      <section className={styles.card} aria-labelledby="queue-title">
        <div className={styles.header}>
          <span className={styles.window}>{WINDOW_NAMES[data?.window] ?? 'Waiting room'}</span>
          {data?.opensAt && data.window !== 'always-on' && <span className={`${styles.opens} num`}>Opens {formatTime(data.opensAt)}</span>}
        </div>

        <div className={styles.body}>
          <h1 id="queue-title" className={styles.title}>
            {data?.status === 'ADMITTED' ? 'It’s your turn' : 'You’re in the queue'}
          </h1>
          <p className={styles.lede}>
            {beforeOpening
              ? 'Booking hasn’t opened yet. Everyone who arrives before the opening is let in by arrival order, so there is no advantage in refreshing at the last second.'
              : 'Bookings are let through a few at a time so the site stays fast for everyone. You’ll move on to passenger details automatically.'}
          </p>

          {place.isError ? (
            <Alert tone="error" title="We couldn’t reach the waiting room.">
              Your place is kept.{' '}
              <Button variant="secondary" size="sm" onClick={() => place.refetch()}>
                Try again
              </Button>
            </Alert>
          ) : !waiting ? (
            <div className={styles.stats} aria-busy="true">
              <Skeleton height={56} />
              <Skeleton height={56} />
            </div>
          ) : (
            <>
              <dl className={styles.stats}>
                <div>
                  <dt>Your position</dt>
                  <dd className="num">{count.format(position)}</dd>
                </div>
                <div>
                  <dt>Estimated wait</dt>
                  <dd>{formatWait(data.etaSeconds)}</dd>
                </div>
              </dl>
              <div
                className={styles.meter}
                role="progressbar"
                aria-label="Progress through the queue"
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuenow={progress}
              >
                <span style={{ width: `${Math.max(progress, 2)}%` }} />
              </div>
              <p className={styles.live} aria-live="polite">
                {data.ahead === 0 ? 'You’re next.' : `${count.format(data.ahead)} ${data.ahead === 1 ? 'person' : 'people'} ahead of you.`}{' '}
                <span className={styles.muted}>{count.format(data.joined)} joined this window.</span>
              </p>
            </>
          )}
        </div>

        <ul className={styles.notes}>
          <li>Keep this tab open. Refreshing or opening the page again won’t lose your place.</li>
          <li>One place per account. Your turn lasts 10 minutes to start a booking.</li>
        </ul>

        <div className={styles.footer}>
          <Link to="/">Leave the queue</Link>
        </div>
      </section>
    </div>
  )
}

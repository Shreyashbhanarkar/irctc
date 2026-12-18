import { useCallback, useEffect, useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { api } from '../../lib/api.js'
import { useAuth } from '../../lib/auth.jsx'
import { formatFare, formatShortDate } from '../../lib/format.js'
import { berthLabel, statusLabel } from '../../lib/booking.js'
import { Alert } from '../../components/Alert.jsx'
import { Button } from '../../components/Button.jsx'
import { Skeleton } from '../../components/Skeleton.jsx'
import { useDebounced } from '../../components/useDebounced.js'
import { usePageTitle } from '../../components/usePageTitle.js'
import { BOOKING_STATUS, formatCompact, formatInstant, PAYMENT_STATUS, useAdmin } from './adminApi.js'
import styles from './Admin.module.css'

const PAGE_SIZE = 25

function Badge({ map, status }) {
  const { label, tone } = map[status] ?? { label: status, tone: 'neutral' }
  return <span className={`${styles.badge} ${styles[tone]}`}>{label}</span>
}

function PageHeader({ title, description, children }) {
  return (
    <header className={styles.pageHeader}>
      <div>
        <h1 className={styles.pageTitle}>{title}</h1>
        {description && <p className={styles.pageDescription}>{description}</p>}
      </div>
      {children}
    </header>
  )
}

function Stat({ label, value, hint }) {
  return (
    <div className={styles.stat}>
      <p className={styles.statLabel}>{label}</p>
      <p className={`${styles.statValue} num`}>{value}</p>
      {hint && <p className={styles.statHint}>{hint}</p>}
    </div>
  )
}

function LoadingRows({ columns, rows = 6 }) {
  return Array.from({ length: rows }, (_, r) => (
    <tr key={r}>
      {Array.from({ length: columns }, (_, c) => (
        <td key={c}>
          <Skeleton height={14} width={c === 0 ? '70%' : '55%'} />
        </td>
      ))}
    </tr>
  ))
}

/** URL-backed search, status filter and page number, so views can be linked and refreshed. */
function useListParams() {
  const [params, setParams] = useSearchParams()
  const page = Number(params.get('page') ?? 1)
  const update = useCallback(
    (changes) =>
      setParams(
        (current) => {
          const next = new URLSearchParams(current)
          for (const [k, v] of Object.entries(changes)) {
            if (v === '' || v == null) next.delete(k)
            else next.set(k, v)
          }
          if (!('page' in changes)) next.delete('page')
          return next
        },
        { replace: true },
      ),
    [setParams],
  )
  return { q: params.get('q') ?? '', status: params.get('status') ?? '', page, update }
}

function Toolbar({ list, placeholder, statuses }) {
  const [text, setText] = useState(list.q)
  const debounced = useDebounced(text, 300)
  const { q, update } = list
  useEffect(() => {
    if (debounced !== q) update({ q: debounced })
  }, [debounced, q, update])
  return (
    <div className={styles.toolbar}>
      <input
        type="search"
        className={styles.search}
        placeholder={placeholder}
        aria-label="Search"
        value={text}
        onChange={(e) => setText(e.target.value)}
      />
      {statuses && (
        <select className={styles.select} aria-label="Status" value={list.status} onChange={(e) => list.update({ status: e.target.value })}>
          <option value="">All statuses</option>
          {Object.entries(statuses).map(([value, { label }]) => (
            <option key={value} value={value}>
              {label}
            </option>
          ))}
        </select>
      )}
    </div>
  )
}

function Pager({ list, total }) {
  const pages = Math.max(1, Math.ceil((total ?? 0) / PAGE_SIZE))
  if (!total) return null
  const from = (list.page - 1) * PAGE_SIZE + 1
  const to = Math.min(total, list.page * PAGE_SIZE)
  return (
    <div className={styles.pager}>
      <span className="num">
        {from}–{to} of {total}
      </span>
      <div className={styles.pagerButtons}>
        <Button size="sm" variant="secondary" disabled={list.page <= 1} onClick={() => list.update({ page: list.page - 1 })}>
          Previous
        </Button>
        <Button size="sm" variant="secondary" disabled={list.page >= pages} onClick={() => list.update({ page: list.page + 1 })}>
          Next
        </Button>
      </div>
    </div>
  )
}

/** 14-day bookings, confirmed bookings stacked on top of the rest. */
function DailyChart({ days }) {
  const max = Math.max(1, ...days.map((d) => d.bookings))
  const width = 640
  const height = 160
  const gap = 8
  const bar = (width - gap * (days.length - 1)) / days.length
  return (
    <figure className={styles.chart}>
      <svg viewBox={`0 0 ${width} ${height + 22}`} role="img" aria-label="Bookings per day, last 14 days">
        {[0.5, 1].map((f) => (
          <line key={f} x1="0" x2={width} y1={height - height * f} y2={height - height * f} className={styles.gridLine} />
        ))}
        {days.map((d, i) => {
          const x = i * (bar + gap)
          const total = (d.bookings / max) * height
          const confirmed = (d.confirmed / max) * height
          return (
            <g key={d.date}>
              <title>{`${formatShortDate(d.date)}: ${d.bookings} bookings, ${d.confirmed} confirmed, ${formatFare(d.revenue)}`}</title>
              <rect x={x} y={height - total} width={bar} height={total} rx="2" className={styles.barAll} />
              <rect x={x} y={height - confirmed} width={bar} height={confirmed} rx="2" className={styles.barConfirmed} />
              {(i % 2 === 1 || days.length <= 7) && (
                <text x={x + bar / 2} y={height + 16} textAnchor="middle" className={styles.axisLabel}>
                  {formatShortDate(d.date).split(', ')[1]}
                </text>
              )}
            </g>
          )
        })}
      </svg>
      <figcaption className={styles.legend}>
        <span>
          <i className={styles.swatchConfirmed} /> Confirmed
        </span>
        <span>
          <i className={styles.swatchAll} /> Other (held, expired, released)
        </span>
      </figcaption>
    </figure>
  )
}

export function AdminOverviewPage() {
  usePageTitle('Admin · Overview')
  const overview = useAdmin('overview')
  const payments = useAdmin('payments/summary')
  const catalog = useAdmin('catalog/summary')
  const o = overview.data
  const p = payments.data
  const count = (rows, status) => rows?.find((r) => r.status === status)?.count ?? 0

  return (
    <>
      <PageHeader title="Overview" description="Bookings, money and inventory at a glance." >
        {p && <span className={styles.providerTag}>Payments: {p.provider === 'razorpay' ? 'Razorpay' : 'Mock provider'}</span>}
      </PageHeader>

      {(overview.isError || payments.isError) && <Alert tone="error">{(overview.error ?? payments.error).message}</Alert>}

      <div className={styles.stats}>
        <Stat label="Bookings today" value={o ? o.todayBookings : '—'} hint={o && `${formatCompact(o.totalBookings)} all time`} />
        <Stat label="Confirmed tickets" value={o ? count(o.byStatus, 'CONFIRMED') : '—'} hint={o && `${count(o.byStatus, 'PENDING_PAYMENT')} awaiting payment`} />
        <Stat label="Collected" value={p ? formatFare(p.collected) : '—'} hint={p && `${formatFare(p.refunded)} refunded`} />
        <Stat label="Timetable" value={catalog.data ? `${catalog.data.trains} trains` : '—'} hint={catalog.data && `${catalog.data.stations} stations`} />
      </div>

      <div className={styles.grid2}>
        <section className={styles.card}>
          <h2 className={styles.cardTitle}>Last 14 days</h2>
          {o ? <DailyChart days={o.daily} /> : <Skeleton height={180} />}
        </section>
        <section className={styles.card}>
          <h2 className={styles.cardTitle}>Bookings by status</h2>
          {o ? (
            <ul className={styles.breakdown}>
              {Object.keys(BOOKING_STATUS).map((s) => {
                const n = count(o.byStatus, s)
                return (
                  <li key={s}>
                    <Link to={`/admin/bookings?status=${s}`}>
                      <Badge map={BOOKING_STATUS} status={s} />
                    </Link>
                    <span className={styles.breakdownBar}>
                      <span style={{ width: `${o.totalBookings ? (n / o.totalBookings) * 100 : 0}%` }} />
                    </span>
                    <span className="num">{n}</span>
                  </li>
                )
              })}
            </ul>
          ) : (
            <Skeleton height={160} />
          )}
        </section>
      </div>

      <section className={styles.card}>
        <h2 className={styles.cardTitle}>Busiest trains</h2>
        <table className={styles.table}>
          <thead>
            <tr>
              <th>Train</th>
              <th className={styles.right}>Bookings</th>
              <th className={styles.right}>Passengers</th>
              <th className={styles.right}>Revenue</th>
            </tr>
          </thead>
          <tbody>
            {!o ? (
              <LoadingRows columns={4} rows={3} />
            ) : o.topTrains.length === 0 ? (
              <tr>
                <td colSpan={4} className={styles.emptyCell}>
                  No confirmed bookings yet.
                </td>
              </tr>
            ) : (
              o.topTrains.map((t) => (
                <tr key={t.trainNumber}>
                  <td>
                    <span className={`${styles.mono} num`}>{t.trainNumber}</span> {t.trainName}
                  </td>
                  <td className={`${styles.right} num`}>{t.bookings}</td>
                  <td className={`${styles.right} num`}>{t.passengers}</td>
                  <td className={`${styles.right} num`}>{formatFare(t.revenue)}</td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </section>
    </>
  )
}

export function AdminBookingsPage() {
  usePageTitle('Admin · Bookings')
  const list = useListParams()
  const { data, isPending, isError, error, isFetching } = useAdmin('bookings', { q: list.q, status: list.status, page: list.page, size: PAGE_SIZE })
  return (
    <>
      <PageHeader title="Bookings" description="Search by PNR, train number, passenger contact name or email." />
      <Toolbar list={list} placeholder="PNR, train no., name or email" statuses={BOOKING_STATUS} />
      {isError && <Alert tone="error">{error.message}</Alert>}
      <div className={`${styles.card} ${styles.flush}`} aria-busy={isFetching}>
        <div className={styles.tableScroll}>
          <table className={styles.table}>
            <thead>
              <tr>
                <th>PNR</th>
                <th>Train</th>
                <th>Journey</th>
                <th>Contact</th>
                <th className={styles.right}>Pax</th>
                <th className={styles.right}>Fare</th>
                <th>Status</th>
                <th>Booked</th>
              </tr>
            </thead>
            <tbody>
              {isPending ? (
                <LoadingRows columns={8} />
              ) : data.items.length === 0 ? (
                <tr>
                  <td colSpan={8} className={styles.emptyCell}>
                    No bookings match.
                  </td>
                </tr>
              ) : (
                data.items.map((b) => (
                  <tr key={b.pnr}>
                    <td>
                      <Link to={`/admin/bookings/${b.pnr}`} className={`${styles.mono} num`}>
                        {b.pnr}
                      </Link>
                    </td>
                    <td>
                      <span className={`${styles.mono} num`}>{b.trainNumber}</span>
                      <span className={styles.sub}>{b.trainName}</span>
                    </td>
                    <td>
                      {b.fromCode} → {b.toCode}
                      <span className={styles.sub}>
                        {formatShortDate(b.journeyDate)} · {b.class} {b.quota}
                      </span>
                    </td>
                    <td>
                      {b.contactName}
                      <span className={styles.sub}>{b.contactEmail}</span>
                    </td>
                    <td className={`${styles.right} num`}>{b.passengers}</td>
                    <td className={`${styles.right} num`}>
                      {formatFare(b.totalFare)}
                      {b.refundedAmount > 0 && <span className={styles.sub}>−{formatFare(b.refundedAmount)}</span>}
                    </td>
                    <td>
                      <Badge map={BOOKING_STATUS} status={b.status} />
                    </td>
                    <td className={styles.nowrap}>{formatInstant(b.bookedAt)}</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
        <Pager list={list} total={data?.total} />
      </div>
    </>
  )
}

export function AdminBookingPage() {
  const { pnr } = useParams()
  usePageTitle(`Admin · PNR ${pnr}`)
  const { data, isPending, isError, error } = useAdmin(`bookings/${pnr}`)
  const payments = useAdmin('payments', { q: pnr })

  if (isPending) return <Skeleton height={240} />
  if (isError) return <Alert tone="error" title="Couldn't load this booking">{error.message}</Alert>
  const b = data.booking
  return (
    <>
      <nav className={styles.breadcrumb} aria-label="Breadcrumb">
        <Link to="/admin/bookings">Bookings</Link>
        <span aria-hidden="true">/</span>
        <span aria-current="page">PNR {b.pnr}</span>
      </nav>
      <PageHeader title={`PNR ${b.pnr}`} description={`${b.trainNumber} ${b.trainName} · ${b.from.name} → ${b.to.name} · ${formatShortDate(b.journeyDate)}`}>
        <Badge map={BOOKING_STATUS} status={b.status} />
      </PageHeader>

      <div className={styles.grid2}>
        <section className={styles.card}>
          <h2 className={styles.cardTitle}>Passengers</h2>
          <table className={styles.table}>
            <thead>
              <tr>
                <th>Name</th>
                <th>Age</th>
                <th>Booked as</th>
                <th>Now</th>
                <th>Berth</th>
              </tr>
            </thead>
            <tbody>
              {b.passengers.map((p) => (
                <tr key={p.index ?? p.name}>
                  <td>{p.name}</td>
                  <td className="num">
                    {p.age} {p.gender}
                  </td>
                  <td className="num">{statusLabel(p.bookedStatus, p.bookedPosition)}</td>
                  <td className="num">{statusLabel(p.status, p.position)}</td>
                  <td className="num">{berthLabel(p)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        <section className={styles.card}>
          <h2 className={styles.cardTitle}>Details</h2>
          <dl className={styles.details}>
            <dt>Contact</dt>
            <dd>
              {data.contact.contactName}
              <span className={styles.sub}>{data.contact.contactEmail}</span>
            </dd>
            <dt>Class / quota</dt>
            <dd>
              {b.class} · {b.quota}
            </dd>
            <dt>Fare</dt>
            <dd className="num">{b.fare ? formatFare(b.fare.total) : '—'}</dd>
            <dt>Refunded</dt>
            <dd className="num">{formatFare(b.refundedAmount ?? 0)}</dd>
            <dt>Booked</dt>
            <dd>{formatInstant(b.bookedAt)}</dd>
            <dt>User id</dt>
            <dd className={styles.mono}>{data.userId}</dd>
          </dl>
        </section>
      </div>

      <section className={styles.card}>
        <h2 className={styles.cardTitle}>Payments</h2>
        <PaymentsTable rows={payments.data?.items} loading={payments.isPending} />
      </section>
    </>
  )
}

function PaymentsTable({ rows, loading }) {
  return (
    <div className={styles.tableScroll}>
      <table className={styles.table}>
        <thead>
          <tr>
            <th>PNR</th>
            <th>Customer</th>
            <th className={styles.right}>Amount</th>
            <th>Status</th>
            <th>Gateway order / payment</th>
            <th>Created</th>
          </tr>
        </thead>
        <tbody>
          {loading ? (
            <LoadingRows columns={6} />
          ) : !rows?.length ? (
            <tr>
              <td colSpan={6} className={styles.emptyCell}>
                No payments match.
              </td>
            </tr>
          ) : (
            rows.map((p) => (
              <tr key={p.id}>
                <td>
                  <Link to={`/admin/bookings/${p.pnr}`} className={`${styles.mono} num`}>
                    {p.pnr}
                  </Link>
                </td>
                <td>
                  {p.contactName}
                  <span className={styles.sub}>{p.contactEmail}</span>
                </td>
                <td className={`${styles.right} num`}>
                  {formatFare(p.amount)}
                  {p.refundedAmount > 0 && <span className={styles.sub}>−{formatFare(p.refundedAmount)}</span>}
                </td>
                <td>
                  <Badge map={PAYMENT_STATUS} status={p.status} />
                  {p.failureReason && <span className={styles.sub}>{p.failureReason}</span>}
                </td>
                <td className={styles.mono}>
                  {p.gatewayOrderId}
                  <span className={styles.sub}>{p.transactionId ?? '—'}</span>
                </td>
                <td className={styles.nowrap}>{formatInstant(p.createdAt)}</td>
              </tr>
            ))
          )}
        </tbody>
      </table>
    </div>
  )
}

export function AdminPaymentsPage() {
  usePageTitle('Admin · Payments')
  const list = useListParams()
  const summary = useAdmin('payments/summary')
  const { data, isPending, isError, error } = useAdmin('payments', { q: list.q, status: list.status, page: list.page, size: PAGE_SIZE })
  const s = summary.data
  return (
    <>
      <PageHeader title="Payments" description="Every attempt to pay, with gateway references for reconciliation." />
      <div className={styles.stats}>
        <Stat label="Collected" value={s ? formatFare(s.collected) : '—'} />
        <Stat label="Refunded" value={s ? formatFare(s.refunded) : '—'} />
        <Stat label="Net" value={s ? formatFare(s.net) : '—'} />
        <Stat label="Provider" value={s ? (s.provider === 'razorpay' ? 'Razorpay' : 'Mock') : '—'} hint={s?.provider === 'razorpay' ? 'Test mode keys' : 'Simulated checkout'} />
      </div>
      <Toolbar list={list} placeholder="PNR, order id, payment id or email" statuses={PAYMENT_STATUS} />
      {isError && <Alert tone="error">{error.message}</Alert>}
      <div className={`${styles.card} ${styles.flush}`}>
        <PaymentsTable rows={data?.items} loading={isPending} />
        <Pager list={list} total={data?.total} />
      </div>
    </>
  )
}

export function AdminUsersPage() {
  usePageTitle('Admin · Users')
  const list = useListParams()
  const { user: me } = useAuth()
  const queryClient = useQueryClient()
  const { data, isPending, isError, error } = useAdmin('users', { q: list.q, role: list.status, page: list.page, size: PAGE_SIZE })
  const setRole = useMutation({
    mutationFn: ({ id, role }) => api(`/api/admin/users/${id}/role`, { method: 'PUT', auth: true, body: { role } }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['admin', 'users'] }),
  })
  const unlock = useMutation({
    mutationFn: (id) => api(`/api/admin/users/${id}/unlock`, { method: 'POST', auth: true }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['admin', 'users'] }),
  })
  return (
    <>
      <PageHeader title="Users" description={data ? `${data.total} accounts · ${data.admins} admins. Role changes apply at the user's next sign-in or token refresh.` : 'Accounts and roles.'} />
      <Toolbar list={list} placeholder="Name, email or mobile" statuses={{ user: { label: 'Customers' }, admin: { label: 'Admins' } }} />
      {(isError || setRole.isError || unlock.isError) && <Alert tone="error">{(error ?? setRole.error ?? unlock.error).message}</Alert>}
      <div className={`${styles.card} ${styles.flush}`}>
        <div className={styles.tableScroll}>
          <table className={styles.table}>
            <thead>
              <tr>
                <th>Name</th>
                <th>Mobile</th>
                <th>Role</th>
                <th>Joined</th>
                <th>Last sign-in</th>
                <th className={styles.right}>Actions</th>
              </tr>
            </thead>
            <tbody>
              {isPending ? (
                <LoadingRows columns={6} />
              ) : data.items.length === 0 ? (
                <tr>
                  <td colSpan={6} className={styles.emptyCell}>
                    No users match.
                  </td>
                </tr>
              ) : (
                data.items.map((u) => (
                  <tr key={u.id}>
                    <td>
                      {u.fullName}
                      <span className={styles.sub}>{u.email}</span>
                    </td>
                    <td className="num">{u.mobile}</td>
                    <td>
                      <span className={`${styles.badge} ${u.role === 'admin' ? styles.info : styles.neutral}`}>{u.role === 'admin' ? 'Admin' : 'Customer'}</span>
                      {u.locked && <span className={`${styles.badge} ${styles.danger}`}>Locked</span>}
                    </td>
                    <td className={styles.nowrap}>{formatInstant(u.createdAt)}</td>
                    <td className={styles.nowrap}>{formatInstant(u.lastLoginAt)}</td>
                    <td className={styles.right}>
                      <div className={styles.rowActions}>
                        {u.locked && (
                          <Button size="sm" variant="ghost" loading={unlock.isPending && unlock.variables === u.id} onClick={() => unlock.mutate(u.id)}>
                            Unlock
                          </Button>
                        )}
                        {u.id !== me.id && (
                          <Button
                            size="sm"
                            variant="secondary"
                            loading={setRole.isPending && setRole.variables?.id === u.id}
                            onClick={() => setRole.mutate({ id: u.id, role: u.role === 'admin' ? 'user' : 'admin' })}
                          >
                            {u.role === 'admin' ? 'Remove admin' : 'Make admin'}
                          </Button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
        <Pager list={list} total={data?.total} />
      </div>
    </>
  )
}

export function AdminTrainsPage() {
  usePageTitle('Admin · Trains')
  const [text, setText] = useState('')
  const q = useDebounced(text, 250)
  const { data, isPending, isError, error } = useAdmin('trains', { q })
  return (
    <>
      <PageHeader title="Trains" description="The timetable the search and booking services run on." />
      <div className={styles.toolbar}>
        <input type="search" className={styles.search} placeholder="Train number or name" aria-label="Search trains" value={text} onChange={(e) => setText(e.target.value)} />
      </div>
      {isError && <Alert tone="error">{error.message}</Alert>}
      <div className={`${styles.card} ${styles.flush}`}>
        <div className={styles.tableScroll}>
          <table className={styles.table}>
            <thead>
              <tr>
                <th>Train</th>
                <th>Type</th>
                <th>Route</th>
                <th>Departs / arrives</th>
                <th>Runs</th>
                <th className={styles.right}>Stops</th>
                <th className={styles.right}>Distance</th>
                <th>Classes</th>
              </tr>
            </thead>
            <tbody>
              {isPending ? (
                <LoadingRows columns={8} />
              ) : data.length === 0 ? (
                <tr>
                  <td colSpan={8} className={styles.emptyCell}>
                    No trains match.
                  </td>
                </tr>
              ) : (
                data.map((t) => (
                  <tr key={t.number}>
                    <td>
                      <span className={`${styles.mono} num`}>{t.number}</span>
                      <span className={styles.sub}>{t.name}</span>
                    </td>
                    <td>{t.type}</td>
                    <td>
                      {t.from} → {t.to}
                    </td>
                    <td className="num">
                      {t.departure?.slice(0, 5)} – {t.arrival?.slice(0, 5)}
                    </td>
                    <td>
                      <span className={styles.days} aria-label={t.days.length === 7 ? 'Daily' : t.days.join(', ')}>
                        {['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'].map((d) => (
                          <span key={d} className={`${styles.day} ${t.days.includes(d) ? styles.dayOn : ''}`} aria-hidden="true">
                            {d[0]}
                          </span>
                        ))}
                      </span>
                    </td>
                    <td className={`${styles.right} num`}>{t.stops}</td>
                    <td className={`${styles.right} num`}>{t.distanceKm} km</td>
                    <td>
                      <div className={styles.chips}>
                        {t.classes.map((c) => (
                          <span key={c} className={styles.chip}>
                            {c}
                          </span>
                        ))}
                      </div>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>
    </>
  )
}

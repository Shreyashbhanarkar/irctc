import { Navigate, NavLink, Outlet, useLocation } from 'react-router'
import { useAuth } from '../../lib/auth.jsx'
import { Skeleton } from '../../components/Skeleton.jsx'
import styles from './Admin.module.css'

const SECTIONS = [
  { to: '/admin', label: 'Overview', end: true, icon: 'M3 13h8V3H3zm0 8h8v-6H3zm10 0h8V11h-8zm0-18v6h8V3z' },
  { to: '/admin/bookings', label: 'Bookings', icon: 'M4 6h16v4a2 2 0 0 0 0 4v4H4v-4a2 2 0 0 0 0-4z' },
  { to: '/admin/payments', label: 'Payments', icon: 'M3 6h18v12H3zM3 10h18M7 15h4' },
  { to: '/admin/users', label: 'Users', icon: 'M16 19v-1a4 4 0 0 0-4-4H7a4 4 0 0 0-4 4v1M9.5 10a3 3 0 1 0 0-6 3 3 0 0 0 0 6M21 19v-1a4 4 0 0 0-3-3.9M16 4.1a3 3 0 0 1 0 5.8' },
  { to: '/admin/trains', label: 'Trains', icon: 'M7 3h10a3 3 0 0 1 3 3v9a3 3 0 0 1-3 3H7a3 3 0 0 1-3-3V6a3 3 0 0 1 3-3zM4 11h16M8 21l2-3M16 21l-2-3M8 14.5h.01M16 14.5h.01' },
]

function Icon({ path }) {
  return (
    <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <path d={path} />
    </svg>
  )
}

/** Admin shell: only for accounts with the admin role (the API enforces this too). */
export function AdminLayout() {
  const { status, user } = useAuth()
  const location = useLocation()

  if (status === 'loading') {
    return (
      <div className={`container ${styles.shell}`} aria-busy="true">
        <Skeleton height={320} />
      </div>
    )
  }
  if (status !== 'authenticated') {
    return <Navigate to="/sign-in" replace state={{ from: location.pathname }} />
  }
  if (user.role !== 'admin') {
    return (
      <div className={`container ${styles.denied}`}>
        <h1>Admins only</h1>
        <p>This area is for RailBook operations staff. Ask an admin to give your account access.</p>
      </div>
    )
  }

  return (
    <div className={`container ${styles.shell}`}>
      <aside className={styles.sidebar} aria-label="Admin sections">
        <p className={styles.sidebarTitle}>Operations</p>
        <nav className={styles.sideNav}>
          {SECTIONS.map((s) => (
            <NavLink key={s.to} to={s.to} end={s.end} className={({ isActive }) => `${styles.sideLink} ${isActive ? styles.sideLinkActive : ''}`}>
              <Icon path={s.icon} />
              {s.label}
            </NavLink>
          ))}
        </nav>
      </aside>
      <section className={styles.content}>
        <Outlet />
      </section>
    </div>
  )
}

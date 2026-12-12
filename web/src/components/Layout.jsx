import { Link, NavLink, Outlet, useNavigate } from 'react-router'
import { useAuth } from '../lib/auth.jsx'
import styles from './Layout.module.css'

function Logo() {
  return (
    <Link to="/" className={styles.brand} aria-label="RailBook home">
      <svg width="24" height="24" viewBox="0 0 32 32" aria-hidden="true">
        <rect width="32" height="32" rx="6" fill="currentColor" />
        <path d="M10 7v18M22 7v18M10 11h12M10 16h12M10 21h12" stroke="#fff" strokeWidth="2.2" strokeLinecap="round" />
      </svg>
      <span>RailBook</span>
    </Link>
  )
}

function AccountArea() {
  const { status, user, logout } = useAuth()
  const navigate = useNavigate()

  if (status === 'loading') return <span className={styles.accountPlaceholder} aria-hidden="true" />

  if (status === 'authenticated') {
    return (
      <div className={styles.account}>
        <NavLink to="/account" className={styles.accountName}>
          <span className={styles.avatar} aria-hidden="true">
            {user.fullName.charAt(0).toUpperCase()}
          </span>
          <span className={styles.accountLabel}>{user.fullName.split(' ')[0]}</span>
        </NavLink>
        <button
          type="button"
          className={styles.navButton}
          onClick={async () => {
            await logout()
            navigate('/')
          }}
        >
          Sign out
        </button>
      </div>
    )
  }

  return (
    <div className={styles.account}>
      <NavLink to="/sign-in" className={styles.navLink}>
        Sign in
      </NavLink>
      <Link to="/register" className={styles.registerLink}>
        Create account
      </Link>
    </div>
  )
}

export function Layout() {
  const { status } = useAuth()
  return (
    <div className={styles.shell}>
      <a href="#main" className={styles.skip}>
        Skip to content
      </a>
      <header className={styles.header}>
        <div className={`container ${styles.headerInner}`}>
          <Logo />
          <nav aria-label="Primary" className={styles.nav}>
            <NavLink to="/" end className={styles.navLink}>
              Book tickets
            </NavLink>
            {status === 'authenticated' && (
              <NavLink to="/bookings" className={styles.navLink}>
                My bookings
              </NavLink>
            )}
            <NavLink to="/pnr" className={styles.navLink}>
              PNR status
            </NavLink>
          </nav>
          <AccountArea />
        </div>
      </header>

      <main id="main" className={styles.main}>
        <Outlet />
      </main>

      <footer className={styles.footer}>
        <div className={`container ${styles.footerInner}`}>
          <span>© {new Date().getFullYear()} RailBook</span>
          <span>Sample timetable. Times and fares are approximate.</span>
        </div>
      </footer>
    </div>
  )
}

import { useEffect, useRef } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router'
import { useAuth } from '../lib/auth.jsx'
import styles from './Layout.module.css'

function Logo() {
  return (
    <Link to="/" className={styles.brand} aria-label="RailBook home">
      <svg width="30" height="30" viewBox="0 0 512 512" aria-hidden="true">
        <rect width="512" height="512" rx="112" fill="currentColor" />
        <path d="M186 96h140c50 0 78 30 78 76v148c0 26-20 44-46 44H154c-26 0-46-18-46-44V172c0-46 28-76 78-76z" fill="#fff" />
        <rect x="144" y="146" width="224" height="98" rx="22" fill="currentColor" />
        <circle cx="178" cy="306" r="20" fill="#f5b301" />
        <circle cx="334" cy="306" r="20" fill="#f5b301" />
        <path d="M188 364l-34 52M324 364l34 52" stroke="#fff" strokeWidth="22" strokeLinecap="round" />
        <path d="M110 420h292" stroke="#f5b301" strokeWidth="18" strokeLinecap="round" />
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
          onClick={() => {
            // Leave protected pages first, or RequireAuth would bounce to sign-in.
            navigate('/')
            logout()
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

/** After client-side navigation, move focus to the new page so screen readers announce it. */
function useFocusOnNavigate(ref) {
  const { pathname } = useLocation()
  const first = useRef(true)
  useEffect(() => {
    if (first.current) {
      first.current = false
      return
    }
    ref.current?.focus({ preventScroll: true })
    window.scrollTo(0, 0)
  }, [pathname, ref])
}

export function Layout() {
  const { status, user } = useAuth()
  const main = useRef(null)
  useFocusOnNavigate(main)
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
            <NavLink to="/help" className={styles.navLink}>
              Help
            </NavLink>
            {user?.role === 'admin' && (
              <NavLink to="/admin" className={styles.navLink}>
                Admin
              </NavLink>
            )}
          </nav>
          <AccountArea />
        </div>
      </header>

      <main id="main" ref={main} tabIndex={-1} className={styles.main}>
        <Outlet />
      </main>

      <footer className={styles.footer}>
        <div className={`container ${styles.footerInner}`}>
          <div className={styles.footerBrand}>
            <strong>RailBook</strong>
            <span>Train reservations with live availability, a fair Tatkal queue and instant refunds.</span>
          </div>
          <nav className={styles.footerLinks} aria-label="Footer">
            <Link to="/">Book tickets</Link>
            <Link to="/pnr">PNR status</Link>
            <Link to="/bookings">My bookings</Link>
            <Link to="/help">Help &amp; demo accounts</Link>
          </nav>
        </div>
        <div className={`container ${styles.footerNote}`}>
          <span>© {new Date().getFullYear()} RailBook</span>
          <span>Sample timetable. Times and fares are approximate.</span>
        </div>
      </footer>
    </div>
  )
}

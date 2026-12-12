import { Navigate, useLocation } from 'react-router'
import { useAuth } from '../lib/auth.jsx'
import { Skeleton } from '../components/Skeleton.jsx'
import styles from './AccountPage.module.css'
import { usePageTitle } from '../components/usePageTitle.js'

export function AccountPage() {
  usePageTitle('Your account')
  const { status, user } = useAuth()
  const location = useLocation()

  if (status === 'anonymous') return <Navigate to="/sign-in" replace state={{ from: location.pathname }} />

  return (
    <div className={`container ${styles.page}`}>
      <h1 className={styles.title}>Your account</h1>
      <section className={styles.panel} aria-labelledby="profile-heading">
        <h2 id="profile-heading" className={styles.panelTitle}>
          Profile
        </h2>
        <dl className={styles.details}>
          {[
            ['Name', user?.fullName],
            ['Email', user?.email],
            ['Mobile', user && `+91 ${user.mobile.slice(0, 5)} ${user.mobile.slice(5)}`],
          ].map(([label, value]) => (
            <div key={label} className={styles.row}>
              <dt>{label}</dt>
              <dd>{status === 'loading' ? <Skeleton width={180} /> : value}</dd>
            </div>
          ))}
        </dl>
      </section>
    </div>
  )
}

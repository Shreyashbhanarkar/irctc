import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { useAuth } from '../lib/auth.jsx'
import { DEMO_ACCOUNTS, DEMO_PASSWORD } from '../lib/demo.js'
import { Alert } from '../components/Alert.jsx'
import { Button } from '../components/Button.jsx'
import { usePageTitle } from '../components/usePageTitle.js'
import styles from './HelpPage.module.css'

const STEPS = [
  ['Search', 'Pick From and To stations, a date and (optionally) a class, then Search trains.'],
  ['Choose', 'Open a train, pick a class and check live availability per quota: General, Tatkal, Ladies, Senior citizen.'],
  ['Book', 'Add up to 6 passengers with berth preferences. Seats are held for you while you pay.'],
  ['Pay', 'Pay with UPI, card or net banking through Razorpay. The ticket confirms within seconds.'],
  ['Manage', 'My bookings shows every PNR. Cancel some or all passengers; the refund is calculated and paid back automatically.'],
]

export function HelpPage() {
  usePageTitle('Help & demo accounts')
  const { login, status, user, logout } = useAuth()
  const navigate = useNavigate()
  const [busy, setBusy] = useState(null)
  const [error, setError] = useState(null)

  async function signInAs(account) {
    setBusy(account.email)
    setError(null)
    try {
      if (status === 'authenticated') await logout()
      await login({ email: account.email, password: DEMO_PASSWORD })
      navigate(account.role === 'Admin' ? '/admin' : '/')
    } catch (e) {
      setError(e.message)
    } finally {
      setBusy(null)
    }
  }

  return (
    <div className={`container ${styles.page}`}>
      <header className={styles.head}>
        <p className={styles.eyebrow}>Help</p>
        <h1>Try RailBook in two minutes</h1>
        <p className={styles.lead}>
          Use a demo account to explore every role without registering. All demo accounts share the password <code>{DEMO_PASSWORD}</code>.
        </p>
      </header>

      {error && <Alert tone="error" title="Couldn’t sign in">{error}</Alert>}

      <section className={styles.accounts} aria-label="Demo accounts">
        {DEMO_ACCOUNTS.map((a) => (
          <article key={a.email} className={styles.account}>
            <div className={styles.accountTop}>
              <span className={styles.avatar} aria-hidden="true">{a.name.charAt(0)}</span>
              <div>
                <h2>{a.name}</h2>
                <span className={a.role === 'Admin' ? styles.roleAdmin : styles.role}>{a.role}</span>
              </div>
            </div>
            <p className={styles.note}>{a.note}</p>
            <dl className={styles.creds}>
              <dt>Email</dt>
              <dd>{a.email}</dd>
              <dt>Password</dt>
              <dd>{DEMO_PASSWORD}</dd>
            </dl>
            <Button variant={a.role === 'Admin' ? 'primary' : 'secondary'} onClick={() => signInAs(a)} loading={busy === a.email} disabled={busy !== null}>
              {user?.email === a.email ? 'Signed in · open' : `Sign in as ${a.name.split(' ')[0]}`}
            </Button>
          </article>
        ))}
      </section>

      <div className={styles.columns}>
        <section className={styles.panel}>
          <h2>Book a ticket</h2>
          <ol className={styles.steps}>
            {STEPS.map(([title, text]) => (
              <li key={title}>
                <strong>{title}</strong>
                <span>{text}</span>
              </li>
            ))}
          </ol>
        </section>
        <section className={styles.panel}>
          <h2>Test payments</h2>
          <p>Payments run in Razorpay test mode; no real money moves.</p>
          <dl className={styles.creds}>
            <dt>Card</dt>
            <dd>5267 3181 8797 5449</dd>
            <dt>Expiry / CVV</dt>
            <dd>Any future date / 123</dd>
            <dt>OTP</dt>
            <dd>1234</dd>
            <dt>UPI</dt>
            <dd>success@razorpay</dd>
          </dl>
          <h2 className={styles.spaced}>Good to know</h2>
          <ul className={styles.facts}>
            <li>Tatkal opens one day before departure (10:00 AC, 11:00 non-AC). At opening you join a virtual queue.</li>
            <li>An unpaid hold expires after a few minutes and the seats go back on sale.</li>
            <li>Check any ticket without signing in on <Link to="/pnr">PNR status</Link>.</li>
            <li>The Android app uses the same accounts and bookings.</li>
          </ul>
        </section>
      </div>
    </div>
  )
}

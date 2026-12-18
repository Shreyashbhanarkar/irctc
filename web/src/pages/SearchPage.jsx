import { Link } from 'react-router'
import { SearchForm } from '../components/SearchForm.jsx'
import { addDays, todayIst } from '../lib/format.js'
import styles from './SearchPage.module.css'
import { usePageTitle } from '../components/usePageTitle.js'

const POPULAR_ROUTES = [
  ['NDLS', 'New Delhi', 'MMCT', 'Mumbai Central'],
  ['HWH', 'Howrah Jn', 'NDLS', 'New Delhi'],
  ['CSMT', 'Mumbai CSMT', 'PUNE', 'Pune Jn'],
  ['SBC', 'KSR Bengaluru', 'MAS', 'Chennai Central'],
  ['NDLS', 'New Delhi', 'BPL', 'Bhopal Jn'],
  ['MMCT', 'Mumbai Central', 'ADI', 'Ahmedabad Jn'],
]

const FEATURES = [
  { title: 'Live availability', text: 'Seat counts per class and quota, straight from inventory.', icon: 'M4 19V9M10 19V5M16 19v-7M22 19H2' },
  { title: 'Fair Tatkal queue', text: 'A virtual waiting room admits everyone in arrival order.', icon: 'M12 7v5l3 2M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0z' },
  { title: 'Secure payments', text: 'UPI, cards and net banking through Razorpay.', icon: 'M12 3l8 3v6c0 4.5-3.4 8.3-8 9-4.6-.7-8-4.5-8-9V6zM9 12l2 2 4-4' },
  { title: 'Automatic refunds', text: 'Cancellations and unconfirmed waitlists refund on their own.', icon: 'M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5' },
]

const RULES = [
  ['Advance booking', 'Tickets open 120 days before the journey date.'],
  ['Tatkal', 'Opens one day before departure: 10:00 for AC classes, 11:00 for non-AC.'],
  ['Identity proof', 'One passenger per ticket must carry original photo ID while travelling.'],
  ['Waitlist', 'Waitlisted tickets are confirmed automatically if seats are released.'],
]

export function SearchPage() {
  usePageTitle(null)
  const tomorrow = addDays(todayIst(), 1)

  return (
    <>
      <section className={styles.hero} aria-labelledby="search-heading">
        <div className={`container ${styles.heroInner}`}>
          <p className={styles.eyebrow}>Indian Railways reservations</p>
          <h1 id="search-heading">Book train tickets</h1>
          <p className={styles.lede}>Search trains between stations and compare departure times, journey duration and fares.</p>
        </div>
      </section>

      <div className="container">
        <div className={styles.searchCard}>
          <SearchForm />
        </div>

        <ul className={styles.features} aria-label="Why RailBook">
          {FEATURES.map((f) => (
            <li key={f.title} className={styles.feature}>
              <span className={styles.featureIcon} aria-hidden="true">
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                  <path d={f.icon} />
                </svg>
              </span>
              <span>
                <strong>{f.title}</strong>
                <span className={styles.featureText}>{f.text}</span>
              </span>
            </li>
          ))}
        </ul>

      <div className={styles.columns}>
        <section className={styles.panel} aria-labelledby="popular-heading">
          <h2 id="popular-heading" className={styles.panelTitle}>
            Popular routes
          </h2>
          <ul className={styles.routes}>
            {POPULAR_ROUTES.map(([fromCode, fromName, toCode, toName]) => (
              <li key={`${fromCode}-${toCode}`}>
                <Link to={`/trains?from=${fromCode}&to=${toCode}&date=${tomorrow}`} className={styles.route}>
                  <span className={styles.routeNames}>
                    {fromName}
                    <span className={styles.arrow} aria-label="to">
                      →
                    </span>
                    {toName}
                  </span>
                  <span className={`${styles.routeCodes} num`}>
                    {fromCode} – {toCode}
                  </span>
                </Link>
              </li>
            ))}
          </ul>
        </section>

        <section className={styles.panel} aria-labelledby="rules-heading">
          <h2 id="rules-heading" className={styles.panelTitle}>
            Before you book
          </h2>
          <dl className={styles.rules}>
            {RULES.map(([term, description]) => (
              <div key={term} className={styles.rule}>
                <dt>{term}</dt>
                <dd>{description}</dd>
              </div>
            ))}
          </dl>
        </section>
      </div>
      </div>
    </>
  )
}

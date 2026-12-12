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
    <div className="container">
      <section className={styles.searchSection} aria-labelledby="search-heading">
        <div className={styles.heading}>
          <h1 id="search-heading">Book train tickets</h1>
          <p>Search trains between stations and compare departure times, journey duration and fares.</p>
        </div>
        <div className={styles.searchCard}>
          <SearchForm />
        </div>
      </section>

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
  )
}

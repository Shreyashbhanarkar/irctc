import { STATUS } from '../lib/booking.js'
import styles from './StatusBadge.module.css'

export function StatusBadge({ status }) {
  const { label, tone } = STATUS[status] ?? { label: status, tone: 'neutral' }
  return <span className={`${styles.badge} ${styles[tone]}`}>{label}</span>
}

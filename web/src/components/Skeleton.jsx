import styles from './Skeleton.module.css'

export function Skeleton({ width = '100%', height = 14, className = '' }) {
  return <span className={`${styles.skeleton} ${className}`} style={{ width, height }} aria-hidden="true" />
}

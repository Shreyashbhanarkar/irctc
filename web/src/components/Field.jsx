import { useId } from 'react'
import styles from './Field.module.css'

/** Label + control + hint/error, wired up for screen readers. */
export function Field({ label, hint, error, children, className = '' }) {
  const id = useId()
  const describedBy = error ? `${id}-error` : hint ? `${id}-hint` : undefined
  return (
    <div className={`${styles.field} ${className}`}>
      <label className={styles.label} htmlFor={id}>
        {label}
      </label>
      {children({ id, 'aria-describedby': describedBy, 'aria-invalid': error ? true : undefined })}
      {error ? (
        <p id={`${id}-error`} className={styles.error}>
          {error}
        </p>
      ) : hint ? (
        <p id={`${id}-hint`} className={styles.hint}>
          {hint}
        </p>
      ) : null}
    </div>
  )
}

export function TextInput({ invalid, className = '', ...props }) {
  return <input className={`${styles.input} ${className}`} data-invalid={invalid || props['aria-invalid'] || undefined} {...props} />
}

export function SelectInput({ className = '', children, ...props }) {
  return (
    <select className={`${styles.input} ${styles.select} ${className}`} {...props}>
      {children}
    </select>
  )
}

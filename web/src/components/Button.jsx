import styles from './Button.module.css'

export function Button({ variant = 'primary', size = 'md', loading = false, block = false, className = '', children, disabled, ...props }) {
  const classes = [styles.button, styles[variant], styles[size], block && styles.block, className].filter(Boolean).join(' ')
  return (
    <button className={classes} disabled={disabled || loading} aria-busy={loading || undefined} {...props}>
      {loading && <span className={styles.spinner} aria-hidden="true" />}
      <span className={loading ? styles.labelLoading : undefined}>{children}</span>
    </button>
  )
}

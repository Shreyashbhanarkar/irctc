import { useState } from 'react'
import { Link, Navigate, useLocation, useNavigate } from 'react-router'
import { useAuth } from '../lib/auth.jsx'
import { ApiError } from '../lib/api.js'
import { Alert } from '../components/Alert.jsx'
import { Button } from '../components/Button.jsx'
import { Field, TextInput } from '../components/Field.jsx'
import styles from './AuthPages.module.css'
import { usePageTitle } from '../components/usePageTitle.js'

function useAfterAuth() {
  const location = useLocation()
  const navigate = useNavigate()
  const target = location.state?.from ?? '/'
  return () => navigate(target, { replace: true })
}

function PasswordInput(props) {
  const [visible, setVisible] = useState(false)
  return (
    <div className={styles.passwordWrap}>
      <TextInput {...props} type={visible ? 'text' : 'password'} className={styles.passwordInput} />
      <button type="button" className={styles.reveal} onClick={() => setVisible((v) => !v)} aria-pressed={visible}>
        {visible ? 'Hide' : 'Show'}
      </button>
    </div>
  )
}

function AuthCard({ title, subtitle, children, footer }) {
  usePageTitle(title)
  return (
    <div className={styles.page}>
      <div className={styles.card}>
        <h1 className={styles.title}>{title}</h1>
        {subtitle && <p className={styles.subtitle}>{subtitle}</p>}
        {children}
      </div>
      {footer && <p className={styles.footer}>{footer}</p>}
    </div>
  )
}

export function SignInPage() {
  const { status, login } = useAuth()
  const done = useAfterAuth()
  const [form, setForm] = useState({ email: '', password: '' })
  const [error, setError] = useState(null)
  const [fieldErrors, setFieldErrors] = useState({})
  const [submitting, setSubmitting] = useState(false)

  if (status === 'authenticated' && !submitting) return <Navigate to="/" replace />

  async function submit(event) {
    event.preventDefault()
    setSubmitting(true)
    setError(null)
    setFieldErrors({})
    try {
      await login(form)
      done()
    } catch (err) {
      if (err instanceof ApiError && Object.keys(err.fieldErrors).length) setFieldErrors(err.fieldErrors)
      else setError(err instanceof ApiError ? err.message : 'Something went wrong. Please try again.')
      setSubmitting(false)
    }
  }

  const update = (key) => (event) => setForm((f) => ({ ...f, [key]: event.target.value }))

  return (
    <AuthCard
      title="Sign in"
      subtitle="Use the email and password for your RailBook account."
      footer={
        <>
          New to RailBook? <Link to="/register">Create an account</Link> · <Link to="/help">Use a demo account</Link>
        </>
      }
    >
      <form className={styles.form} onSubmit={submit} noValidate>
        {error && <Alert tone="error" title={error} />}
        <Field label="Email" error={fieldErrors.email}>
          {(props) => <TextInput {...props} type="email" autoComplete="email" value={form.email} onChange={update('email')} required autoFocus />}
        </Field>
        <Field label="Password" error={fieldErrors.password}>
          {(props) => <PasswordInput {...props} autoComplete="current-password" value={form.password} onChange={update('password')} required />}
        </Field>
        <Button type="submit" block loading={submitting}>
          Sign in
        </Button>
      </form>
    </AuthCard>
  )
}

export function RegisterPage() {
  const { status, register } = useAuth()
  const done = useAfterAuth()
  const [form, setForm] = useState({ fullName: '', email: '', mobile: '', password: '' })
  const [error, setError] = useState(null)
  const [fieldErrors, setFieldErrors] = useState({})
  const [submitting, setSubmitting] = useState(false)

  if (status === 'authenticated' && !submitting) return <Navigate to="/" replace />

  async function submit(event) {
    event.preventDefault()
    setSubmitting(true)
    setError(null)
    setFieldErrors({})
    try {
      await register(form)
      done()
    } catch (err) {
      if (err instanceof ApiError && Object.keys(err.fieldErrors).length) {
        setFieldErrors(err.fieldErrors)
      } else if (err instanceof ApiError && err.code === 'email_taken') {
        setFieldErrors({ email: err.message })
      } else if (err instanceof ApiError && err.code === 'mobile_taken') {
        setFieldErrors({ mobile: err.message })
      } else {
        setError(err instanceof ApiError ? err.message : 'Something went wrong. Please try again.')
      }
      setSubmitting(false)
    }
  }

  const update = (key) => (event) => setForm((f) => ({ ...f, [key]: event.target.value }))

  return (
    <AuthCard
      title="Create your account"
      subtitle="You'll need an account to book tickets and manage your journeys."
      footer={
        <>
          Already have an account? <Link to="/sign-in">Sign in</Link>
        </>
      }
    >
      <form className={styles.form} onSubmit={submit} noValidate>
        {error && <Alert tone="error" title={error} />}
        <Field label="Full name" hint="As shown on your photo ID." error={fieldErrors.fullName}>
          {(props) => <TextInput {...props} autoComplete="name" value={form.fullName} onChange={update('fullName')} required autoFocus />}
        </Field>
        <Field label="Email" error={fieldErrors.email}>
          {(props) => <TextInput {...props} type="email" autoComplete="email" value={form.email} onChange={update('email')} required />}
        </Field>
        <Field label="Mobile number" hint="10-digit Indian mobile number." error={fieldErrors.mobile}>
          {(props) => (
            <div className={styles.mobileWrap}>
              <span className={styles.prefix} aria-hidden="true">
                +91
              </span>
              <TextInput
                {...props}
                type="tel"
                inputMode="numeric"
                autoComplete="tel-national"
                value={form.mobile}
                onChange={(e) => setForm((f) => ({ ...f, mobile: e.target.value.replace(/\D/g, '').slice(0, 10) }))}
                className={styles.mobileInput}
                required
              />
            </div>
          )}
        </Field>
        <Field label="Password" hint="At least 8 characters, including a letter and a number." error={fieldErrors.password}>
          {(props) => <PasswordInput {...props} autoComplete="new-password" value={form.password} onChange={update('password')} required />}
        </Field>
        <Button type="submit" block loading={submitting}>
          Create account
        </Button>
      </form>
    </AuthCard>
  )
}

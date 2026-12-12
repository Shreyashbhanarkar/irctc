import { Link } from 'react-router'
import { usePageTitle } from '../components/usePageTitle.js'

export function NotFoundPage() {
  usePageTitle('Page not found')
  return (
    <div className="container" style={{ padding: '64px 24px', textAlign: 'center' }}>
      <h1 style={{ fontSize: 'var(--text-xl)' }}>Page not found</h1>
      <p style={{ marginTop: 8, color: 'var(--color-text-muted)' }}>The page you were looking for doesn’t exist or has moved.</p>
      <p style={{ marginTop: 16 }}>
        <Link to="/">Go to search</Link>
      </p>
    </div>
  )
}

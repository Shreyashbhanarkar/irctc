import { Navigate, useLocation } from 'react-router'
import { useAuth } from '../lib/auth.jsx'

/** Sends anonymous users to sign in, then back to exactly where they were. */
export function RequireAuth({ children }) {
  const { status } = useAuth()
  const location = useLocation()
  if (status === 'anonymous') {
    return <Navigate to="/sign-in" replace state={{ from: location.pathname + location.search }} />
  }
  return children
}

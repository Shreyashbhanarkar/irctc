import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react'
import { api, setAccessToken, setRefreshHandler } from './api.js'

/**
 * Session handling:
 * - Access token lives only in memory (never localStorage).
 * - The refresh token is an httpOnly cookie scoped to /api/auth, so JS can't
 *   read it; on page load we call /api/auth/refresh to restore the session.
 * - Concurrent refreshes are de-duplicated (the server rotates tokens and
 *   treats a replayed token as theft).
 */

const AuthContext = createContext(null)

const REFRESH_EARLY_MS = 60_000

export function AuthProvider({ children }) {
  const [state, setState] = useState({ status: 'loading', user: null, expiresAt: null })
  const refreshPromise = useRef(null)

  const applySession = useCallback((session) => {
    setAccessToken(session?.accessToken ?? null)
    setState(
      session
        ? { status: 'authenticated', user: session.user, expiresAt: session.expiresAt }
        : { status: 'anonymous', user: null, expiresAt: null },
    )
  }, [])

  const refresh = useCallback(() => {
    if (!refreshPromise.current) {
      refreshPromise.current = api('/api/auth/refresh', { method: 'POST' })
        // 204 (no session cookie) resolves to null: an anonymous visit, not an error.
        .then((session) => {
          applySession(session)
          return Boolean(session)
        })
        .catch(() => {
          applySession(null)
          return false
        })
        .finally(() => {
          refreshPromise.current = null
        })
    }
    return refreshPromise.current
  }, [applySession])

  // Restore the session on load, and let api() refresh on a 401.
  useEffect(() => {
    setRefreshHandler(refresh)
    refresh()
  }, [refresh])

  // Renew the access token shortly before it expires.
  useEffect(() => {
    if (!state.expiresAt) return undefined
    const delay = new Date(state.expiresAt).getTime() - Date.now() - REFRESH_EARLY_MS
    const timer = setTimeout(refresh, Math.max(delay, 5_000))
    return () => clearTimeout(timer)
  }, [state.expiresAt, refresh])

  const login = useCallback(
    async (credentials) => applySession(await api('/api/auth/login', { method: 'POST', body: credentials })),
    [applySession],
  )

  const register = useCallback(
    async (details) => applySession(await api('/api/auth/register', { method: 'POST', body: details })),
    [applySession],
  )

  const logout = useCallback(async () => {
    try {
      await api('/api/auth/logout', { method: 'POST' })
    } finally {
      applySession(null)
    }
  }, [applySession])

  const value = useMemo(
    () => ({ status: state.status, user: state.user, login, register, logout }),
    [state.status, state.user, login, register, logout],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth() {
  const context = useContext(AuthContext)
  if (!context) throw new Error('useAuth must be used inside <AuthProvider>')
  return context
}

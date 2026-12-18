import { createContext, createElement, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react'
import * as SecureStore from 'expo-secure-store'
import { api, setAccessToken, setRefreshHandler } from './api'

const KEY = 'rb_session'
const AuthContext = createContext(null)

export function AuthProvider({ children }) {
  const [user, setUser] = useState(null)
  const [ready, setReady] = useState(false)
  const refreshing = useRef(null)

  const apply = useCallback(async (session) => {
    setAccessToken(session?.accessToken ?? null)
    setUser(session?.user ?? null)
    if (session) await SecureStore.setItemAsync(KEY, JSON.stringify(session))
    else await SecureStore.deleteItemAsync(KEY)
  }, [])

  const refresh = useCallback(() => {
    refreshing.current ??= api('/api/auth/refresh', { method: 'POST' })
      .then(async (session) => {
        await apply(session)
        return true
      })
      .catch(async () => {
        await apply(null)
        return false
      })
      .finally(() => (refreshing.current = null))
    return refreshing.current
  }, [apply])

  useEffect(() => {
    setRefreshHandler(refresh)
    SecureStore.getItemAsync(KEY)
      .then((raw) => {
        const session = raw ? JSON.parse(raw) : null
        setAccessToken(session?.accessToken ?? null)
        setUser(session?.user ?? null)
      })
      .catch(() => {})
      .finally(() => setReady(true))
  }, [refresh])

  const value = useMemo(
    () => ({
      user,
      ready,
      login: async (credentials) => apply(await api('/api/auth/login', { method: 'POST', body: credentials })),
      register: async (details) => apply(await api('/api/auth/register', { method: 'POST', body: details })),
      logout: async () => {
        await api('/api/auth/logout', { method: 'POST' }).catch(() => {})
        await apply(null)
      },
    }),
    [user, ready, apply],
  )

  return createElement(AuthContext.Provider, { value }, children)
}

export const useAuth = () => useContext(AuthContext)

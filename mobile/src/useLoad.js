import { useCallback, useEffect, useRef, useState } from 'react'

/** Runs an async loader, exposing { data, error, loading, reload }. Optional polling while poll(data) is true. */
export function useLoad(loader, deps, { poll, interval = 2000, enabled = true } = {}) {
  const [state, setState] = useState({ data: null, error: null, loading: enabled })
  const alive = useRef(true)
  const latest = useRef(loader)
  latest.current = loader

  const reload = useCallback(async (quiet = false) => {
    if (!quiet) setState((s) => ({ ...s, loading: true, error: null }))
    try {
      const data = await latest.current()
      if (alive.current) setState({ data, error: null, loading: false })
      return data
    } catch (error) {
      if (alive.current) setState((s) => ({ ...s, error, loading: false }))
      return null
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps)

  useEffect(() => {
    alive.current = true
    if (enabled) reload()
    return () => {
      alive.current = false
    }
  }, [reload, enabled])

  useEffect(() => {
    if (!poll || !state.data || !poll(state.data)) return undefined
    const id = setTimeout(() => reload(true), interval)
    return () => clearTimeout(id)
  }, [state.data, poll, interval, reload])

  return { ...state, reload }
}

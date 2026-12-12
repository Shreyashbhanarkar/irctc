import { useId, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api, query } from '../lib/api.js'
import { useDebounced } from './useDebounced.js'
import fieldStyles from './Field.module.css'
import styles from './StationInput.module.css'

/**
 * Station autocomplete (WAI-ARIA combobox). Matches station code, name or
 * city. Arrow keys move, Enter picks, Escape closes.
 */
export function StationInput({ label, value, onChange, error, placeholder = 'Station name or code', autoFocus }) {
  const id = useId()
  const listId = `${id}-list`
  const [text, setText] = useState(value ? value.name : '')
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(0)
  const [syncedValue, setSyncedValue] = useState(value)
  const inputRef = useRef(null)

  // Parent changed the value (e.g. swap button): show the new station name.
  if (value !== syncedValue) {
    setSyncedValue(value)
    setText(value ? value.name : '')
  }

  const term = useDebounced(text.trim())
  const enabled = open && term.length > 0 && !(value && term === value.name)
  const { data: stations = [], isFetching } = useQuery({
    queryKey: ['stations', term],
    queryFn: ({ signal }) => api(`/api/stations${query({ q: term, limit: 8 })}`, { signal }),
    enabled,
    staleTime: 10 * 60_000,
  })
  const showList = enabled && (stations.length > 0 || !isFetching)

  function select(station) {
    onChange(station)
    setSyncedValue(station)
    setText(station.name)
    setOpen(false)
  }

  function onKeyDown(event) {
    if (!showList) {
      if (event.key === 'ArrowDown') setOpen(true)
      return
    }
    if (event.key === 'ArrowDown') {
      event.preventDefault()
      setActive((i) => Math.min(i + 1, stations.length - 1))
    } else if (event.key === 'ArrowUp') {
      event.preventDefault()
      setActive((i) => Math.max(i - 1, 0))
    } else if (event.key === 'Enter' && stations[active]) {
      event.preventDefault()
      select(stations[active])
    } else if (event.key === 'Escape') {
      setOpen(false)
    }
  }

  const errorId = error ? `${id}-error` : undefined

  return (
    <div className={`${fieldStyles.field} ${styles.root}`}>
      <label className={fieldStyles.label} htmlFor={id}>
        {label}
      </label>
      <div className={styles.control}>
        <input
          ref={inputRef}
          id={id}
          className={`${fieldStyles.input} ${styles.input}`}
          type="text"
          role="combobox"
          autoComplete="off"
          spellCheck={false}
          autoFocus={autoFocus}
          placeholder={placeholder}
          value={text}
          aria-expanded={showList}
          aria-controls={listId}
          aria-autocomplete="list"
          aria-activedescendant={showList && stations[active] ? `${id}-opt-${active}` : undefined}
          aria-invalid={error ? true : undefined}
          aria-describedby={errorId}
          data-invalid={error ? true : undefined}
          onChange={(event) => {
            setText(event.target.value)
            setActive(0)
            setOpen(true)
            if (value) onChange(null)
          }}
          onFocus={(event) => event.target.select()}
          onBlur={() => setOpen(false)}
          onKeyDown={onKeyDown}
        />
        {value && <span className={`${styles.code} num`}>{value.code}</span>}
      </div>

      {showList && (
        <ul id={listId} role="listbox" className={styles.list} aria-label={`${label} suggestions`}>
          {stations.length === 0 ? (
            <li className={styles.empty}>No stations match “{term}”</li>
          ) : (
            stations.map((station, index) => (
              <li
                key={station.code}
                id={`${id}-opt-${index}`}
                role="option"
                aria-selected={index === active}
                className={styles.option}
                onMouseDown={(event) => {
                  event.preventDefault()
                  select(station)
                }}
                onMouseEnter={() => setActive(index)}
              >
                <span className={`${styles.optionCode} num`}>{station.code}</span>
                <span className={styles.optionText}>
                  <span className={styles.optionName}>{station.name}</span>
                  <span className={styles.optionCity}>{station.city}</span>
                </span>
              </li>
            ))
          )}
        </ul>
      )}

      {error && (
        <p id={errorId} className={fieldStyles.error}>
          {error}
        </p>
      )}
    </div>
  )
}

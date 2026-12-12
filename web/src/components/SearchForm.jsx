import { useState } from 'react'
import { useNavigate } from 'react-router'
import { Button } from './Button.jsx'
import { Field, SelectInput, TextInput } from './Field.jsx'
import { StationInput } from './StationInput.jsx'
import { ADVANCE_RESERVATION_DAYS, addDays, todayIst } from '../lib/format.js'
import { TRAVEL_CLASSES } from '../lib/classes.js'
import styles from './SearchForm.module.css'

export function SearchForm({ initial = {}, compact = false, onSubmitted }) {
  const navigate = useNavigate()
  const today = todayIst()
  const lastDate = addDays(today, ADVANCE_RESERVATION_DAYS)

  const [from, setFrom] = useState(initial.from ?? null)
  const [to, setTo] = useState(initial.to ?? null)
  const [date, setDate] = useState(initial.date ?? addDays(today, 1))
  const [travelClass, setTravelClass] = useState(initial.travelClass ?? '')
  const [errors, setErrors] = useState({})

  function validate() {
    const next = {}
    if (!from) next.from = 'Choose a departure station.'
    if (!to) next.to = 'Choose a destination station.'
    if (from && to && from.code === to.code) next.to = 'Destination must differ from departure.'
    if (!date) next.date = 'Choose a travel date.'
    else if (date < today || date > lastDate) next.date = `Choose a date within the next ${ADVANCE_RESERVATION_DAYS} days.`
    setErrors(next)
    return Object.keys(next).length === 0
  }

  function submit(event) {
    event.preventDefault()
    if (!validate()) return
    const params = new URLSearchParams({ from: from.code, to: to.code, date })
    if (travelClass) params.set('class', travelClass)
    navigate(`/trains?${params}`)
    onSubmitted?.()
  }

  function swap() {
    setFrom(to)
    setTo(from)
  }

  return (
    <form className={`${styles.form} ${compact ? styles.compact : ''}`} onSubmit={submit} noValidate aria-label="Search trains">
      <div className={styles.stations}>
        <StationInput label="From" value={from} onChange={setFrom} error={errors.from} autoFocus={!compact && !from} />
        <button type="button" className={styles.swap} onClick={swap} aria-label="Swap departure and destination" title="Swap">
          <svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
            <path d="M4.5 3 2 5.5 4.5 8M2 5.5h9M11.5 8 14 10.5 11.5 13M14 10.5H5" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
          </svg>
        </button>
        <StationInput label="To" value={to} onChange={setTo} error={errors.to} />
      </div>

      <Field label="Date of journey" error={errors.date} className={styles.date}>
        {(props) => (
          <>
            <TextInput {...props} type="date" min={today} max={lastDate} value={date} onChange={(e) => setDate(e.target.value)} required />
            {!compact && !errors.date && (
              <div className={styles.quickDates}>
                <button type="button" onClick={() => setDate(today)} aria-pressed={date === today}>
                  Today
                </button>
                <button type="button" onClick={() => setDate(addDays(today, 1))} aria-pressed={date === addDays(today, 1)}>
                  Tomorrow
                </button>
              </div>
            )}
          </>
        )}
      </Field>

      <Field label="Class" className={styles.class}>
        {(props) => (
          <SelectInput {...props} value={travelClass} onChange={(e) => setTravelClass(e.target.value)}>
            <option value="">All classes</option>
            {TRAVEL_CLASSES.map(([code, name]) => (
              <option key={code} value={code}>
                {name} ({code})
              </option>
            ))}
          </SelectInput>
        )}
      </Field>

      <div className={styles.submit}>
        <Button type="submit" block>
          Search trains
        </Button>
      </div>
    </form>
  )
}

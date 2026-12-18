import { useMemo, useState } from 'react'
import { Pressable, Switch, Text, View } from 'react-native'
import { api, ApiError, newIdempotencyKey } from '../api'
import { admissionHeaders, clearPass } from '../admission'
import { berthOptions, GENDERS, MAX_PASSENGERS, QUOTAS } from '../domain'
import { dayLabel, rupees, time } from '../format'
import { colors, space } from '../theme'
import { Button, Card, Chip, Field, H2, Label, Muted, Notice, Screen } from '../ui'

const blank = () => ({ name: '', age: '', gender: '', berthPreference: '' })

export default function BookScreen({ route, navigation }) {
  const p = route.params
  const max = MAX_PASSENGERS[p.quota] ?? 6
  const berths = berthOptions(p.class)
  const idempotencyKey = useMemo(() => newIdempotencyKey(), [])
  const [passengers, setPassengers] = useState([blank()])
  const [onlyIfConfirmed, setOnlyIfConfirmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(null)
  const [fieldErrors, setFieldErrors] = useState({})

  const update = (i, key, value) => setPassengers((list) => list.map((x, j) => (j === i ? { ...x, [key]: value } : x)))

  async function submit() {
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      const booking = await api('/api/bookings', {
        method: 'POST',
        auth: true,
        headers: { 'Idempotency-Key': idempotencyKey, ...admissionHeaders() },
        body: {
          train: p.train,
          date: p.date,
          from: p.from,
          to: p.to,
          class: p.class,
          quota: p.quota,
          onlyIfConfirmed,
          passengers: passengers.map((x) => ({ name: x.name.trim(), age: x.age === '' ? 0 : Number(x.age), gender: x.gender, berthPreference: x.berthPreference || null })),
        },
      })
      clearPass()
      navigation.replace('Booking', { pnr: booking.pnr })
    } catch (e) {
      if (e instanceof ApiError && e.code === 'admission_required') {
        navigation.navigate('Queue')
      } else if (e instanceof ApiError && Object.keys(e.fieldErrors).length) {
        setFieldErrors(e.fieldErrors)
        setError('Check the highlighted details.')
      } else {
        setError(e.message)
      }
    } finally {
      setBusy(false)
    }
  }

  const fieldError = (i, key) => fieldErrors[`passengers[${i}].${key}`] ?? fieldErrors[`passengers[${i}].${key.charAt(0).toUpperCase() + key.slice(1)}`]

  return (
    <Screen>
      <Card>
        <H2>{p.trainName}</H2>
        <Muted>
          #{p.train} · {p.class} {p.className} · {QUOTAS[p.quota]}
        </Muted>
        <Text style={{ marginTop: space(2), color: colors.ink, fontWeight: '600' }}>
          {p.fromName} {time(p.departure)} → {p.toName} {time(p.arrival)}
        </Text>
        <Muted>{dayLabel(p.departure)}</Muted>
      </Card>

      {passengers.map((x, i) => (
        <Card key={i}>
          <View style={{ flexDirection: 'row', justifyContent: 'space-between', marginBottom: space(3) }}>
            <Text style={{ fontWeight: '700', color: colors.ink, fontSize: 16 }}>Passenger {i + 1}</Text>
            {passengers.length > 1 ? (
              <Text style={{ color: colors.danger, fontWeight: '600' }} onPress={() => setPassengers((l) => l.filter((_, j) => j !== i))}>
                Remove
              </Text>
            ) : null}
          </View>
          <Field label="Full name" value={x.name} onChangeText={(v) => update(i, 'name', v)} error={fieldError(i, 'name')} autoCapitalize="words" />
          <Field label="Age" value={x.age} onChangeText={(v) => update(i, 'age', v.replace(/\D/g, ''))} error={fieldError(i, 'age')} keyboardType="number-pad" maxLength={3} />
          <Label>Gender</Label>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap' }}>
            {GENDERS.map((g) => (
              <Chip key={g.code} label={g.name} selected={x.gender === g.code} onPress={() => update(i, 'gender', g.code)} />
            ))}
          </View>
          {fieldError(i, 'gender') ? <Text style={{ color: colors.danger, marginBottom: space(2) }}>{fieldError(i, 'gender')}</Text> : null}
          {berths.length ? (
            <>
              <Label>Berth preference</Label>
              <View style={{ flexDirection: 'row', flexWrap: 'wrap' }}>
                <Chip label="No preference" selected={!x.berthPreference} onPress={() => update(i, 'berthPreference', '')} />
                {berths.map((b) => (
                  <Chip key={b.code} label={b.name} selected={x.berthPreference === b.code} onPress={() => update(i, 'berthPreference', b.code)} />
                ))}
              </View>
            </>
          ) : null}
        </Card>
      ))}

      {passengers.length < max ? <Button title="+ Add passenger" variant="secondary" onPress={() => setPassengers((l) => [...l, blank()])} style={{ marginBottom: space(3) }} /> : <Muted style={{ marginBottom: space(3) }}>Up to {max} passengers on this quota.</Muted>}

      <Card>
        <Pressable onPress={() => setOnlyIfConfirmed((v) => !v)} style={{ flexDirection: 'row', alignItems: 'center' }}>
          <View style={{ flex: 1, paddingRight: space(3) }}>
            <Text style={{ fontWeight: '600', color: colors.ink }}>Book only if confirmed berths are available</Text>
            <Muted style={{ fontSize: 13 }}>Otherwise RAC or waitlist may be allotted.</Muted>
          </View>
          <Switch value={onlyIfConfirmed} onValueChange={setOnlyIfConfirmed} trackColor={{ true: colors.navy }} />
        </Pressable>
      </Card>

      <Card>
        <View style={{ flexDirection: 'row', justifyContent: 'space-between' }}>
          <Muted>
            {rupees(p.fare)} × {passengers.length}
          </Muted>
          <Text style={{ fontWeight: '700', fontSize: 18, color: colors.ink }}>{rupees(p.fare * passengers.length)}</Text>
        </View>
        <Muted style={{ fontSize: 12, marginTop: 4 }}>Final fare is confirmed on the next step.</Muted>
      </Card>

      {error ? <Notice>{error}</Notice> : null}
      <Button title="Continue to payment" onPress={submit} loading={busy} />
    </Screen>
  )
}

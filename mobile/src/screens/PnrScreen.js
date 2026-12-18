import { useState } from 'react'
import { Text, View } from 'react-native'
import { api } from '../api'
import { berthLabel, STATUS, statusLabel, ticketStatus } from '../domain'
import { dayLabel, time } from '../format'
import { colors, space } from '../theme'
import { Badge, Button, Card, Field, H1, H2, Muted, Notice, Screen } from '../ui'

export default function PnrScreen() {
  const [pnr, setPnr] = useState('')
  const [result, setResult] = useState(null)
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)

  async function check() {
    setBusy(true)
    setError(null)
    setResult(null)
    try {
      setResult(await api(`/api/pnr/${pnr}`))
    } catch (e) {
      setError(e.status === 404 ? 'No booking found with this PNR.' : e.message)
    } finally {
      setBusy(false)
    }
  }

  const s = result ? (STATUS[ticketStatus(result)] ?? { label: result.status, tone: 'neutral' }) : null
  return (
    <Screen>
      <H1>PNR status</H1>
      <Muted style={{ marginBottom: space(4) }}>Check the current status of any ticket.</Muted>
      <Card>
        <Field label="PNR number" value={pnr} onChangeText={(v) => setPnr(v.replace(/\D/g, ''))} keyboardType="number-pad" maxLength={10} placeholder="10-digit PNR" onSubmitEditing={check} />
        <Button title="Check status" onPress={check} loading={busy} disabled={pnr.length !== 10} />
      </Card>
      {error ? <Notice>{error}</Notice> : null}
      {result ? (
        <Card>
          <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginBottom: space(2) }}>
            <Text style={{ fontWeight: '700', color: colors.ink, fontSize: 18 }}>{result.pnr}</Text>
            <Badge label={s.label} tone={s.tone} />
          </View>
          <H2>
            {result.trainNumber} {result.trainName}
          </H2>
          <Muted>
            {result.from.name} {time(result.departure)} → {result.to.name} {time(result.arrival)}
          </Muted>
          <Muted>
            {dayLabel(result.departure)} · {result.class} · {result.quota}
          </Muted>
          <View style={{ marginTop: space(3) }}>
            {result.passengers.map((p) => (
              <View key={p.number} style={{ flexDirection: 'row', justifyContent: 'space-between', paddingVertical: space(2), borderTopWidth: 1, borderColor: colors.line }}>
                <Text style={{ color: colors.ink }}>Passenger {p.number}</Text>
                <Text style={{ color: colors.text }}>Booked {statusLabel(p.bookedStatus, p.bookedPosition)}</Text>
                <Text style={{ fontWeight: '700', color: p.status === 'CNF' ? colors.success : colors.warning }}>
                  {statusLabel(p.status, p.position)} {p.coach ? `· ${berthLabel(p)}` : ''}
                </Text>
              </View>
            ))}
          </View>
        </Card>
      ) : null}
    </Screen>
  )
}

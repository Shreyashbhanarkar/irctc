import { Text, View } from 'react-native'
import { api, query } from '../api'
import { useAuth } from '../auth'
import { isBookable, quotaStatus } from '../domain'
import { dayLabel, istInstant, rupees, time } from '../format'
import { colors, space } from '../theme'
import { Badge, Button, Card, H2, Loading, Muted, Notice, Screen } from '../ui'
import { useLoad } from '../useLoad'

export default function TrainScreen({ route, navigation }) {
  const { train, date, from, to } = route.params
  const travelClass = route.params.class
  const { user } = useAuth()
  const { data, error, loading, reload } = useLoad(() => api(`/api/availability${query({ train, date, from, to, class: travelClass })}`), [train, date, from, to, travelClass])

  if (loading && !data) return <Loading label="Checking availability…" />
  if (error)
    return (
      <Screen>
        <Notice title="Couldn’t check availability">{error.message}</Notice>
        <Button title="Try again" variant="secondary" onPress={() => reload()} />
      </Screen>
    )

  function book(q) {
    const params = { train, date, from, to, class: travelClass, quota: q.code, fare: q.fare, trainName: data.trainName, className: data.className, departure: data.departure, arrival: data.arrival, fromName: data.from.name, toName: data.to.name }
    if (!user) navigation.navigate('Login')
    else navigation.navigate('Book', params)
  }

  return (
    <Screen>
      <Card>
        <H2>{data.trainName}</H2>
        <Muted>
          #{data.trainNumber} · {data.class} {data.className}
        </Muted>
        <View style={{ flexDirection: 'row', justifyContent: 'space-between', marginTop: space(3) }}>
          <View>
            <Text style={{ fontSize: 20, fontWeight: '700', color: colors.ink }}>{time(data.departure)}</Text>
            <Muted>{data.from.name}</Muted>
            <Muted style={{ fontSize: 12 }}>{dayLabel(data.departure)}</Muted>
          </View>
          <View style={{ alignItems: 'flex-end' }}>
            <Text style={{ fontSize: 20, fontWeight: '700', color: colors.ink }}>{time(data.arrival)}</Text>
            <Muted>{data.to.name}</Muted>
            <Muted style={{ fontSize: 12 }}>{dayLabel(data.arrival)}</Muted>
          </View>
        </View>
      </Card>

      <Text style={{ fontWeight: '700', color: colors.ink, marginBottom: space(2), marginTop: space(1) }}>Choose a quota</Text>
      {data.quotas.map((q) => {
        const s = quotaStatus(q)
        return (
          <Card key={q.code}>
            <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' }}>
              <View>
                <Text style={{ fontWeight: '700', color: colors.ink, fontSize: 16 }}>{q.name}</Text>
                <Muted>{rupees(q.fare)} per passenger</Muted>
              </View>
              <Badge label={s.text} tone={s.tone} />
            </View>
            {!q.open && q.opensAt ? <Muted style={{ marginTop: space(2) }}>Opens {istInstant(q.opensAt)} IST</Muted> : null}
            <Button
              style={{ marginTop: space(3) }}
              small
              title={!q.open ? 'Not open yet' : q.status === 'REGRET' ? 'Not available' : user ? 'Book now' : 'Sign in to book'}
              disabled={!isBookable(q)}
              onPress={() => book(q)}
            />
          </Card>
        )
      })}
    </Screen>
  )
}

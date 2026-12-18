import { useEffect } from 'react'
import { Text, View } from 'react-native'
import { api } from '../api'
import { savePass } from '../admission'
import { colors, space } from '../theme'
import { Button, Card, H1, Loading, Muted, Notice, Screen } from '../ui'
import { useLoad } from '../useLoad'

async function place() {
  const me = await api('/api/queue/me', { auth: true })
  return me.status === 'NOT_JOINED' ? api('/api/queue/join', { method: 'POST', auth: true }) : me
}

function wait(seconds) {
  if (seconds == null) return '—'
  if (seconds < 60) return 'Under a minute'
  const m = Math.round(seconds / 60)
  return m < 60 ? `About ${m} min` : `About ${Math.floor(m / 60)} h ${m % 60} min`
}

export default function QueueScreen({ navigation }) {
  const { data, error, loading, reload } = useLoad(place, [], { poll: (d) => d.status === 'WAITING', interval: 3000 })

  useEffect(() => {
    if (data?.status === 'ADMITTED') {
      savePass(data.pass, data.passExpiresAt)
      const id = setTimeout(() => navigation.goBack(), 800)
      return () => clearTimeout(id)
    }
    return undefined
  }, [data, navigation])

  if (loading && !data) return <Loading label="Joining the queue…" />
  return (
    <Screen>
      <H1>{data?.status === 'ADMITTED' ? 'It’s your turn' : 'You’re in the queue'}</H1>
      <Muted style={{ marginBottom: space(4) }}>Tatkal opening is busy. Keep this screen open; we’ll take you back to booking when it’s your turn.</Muted>
      {error ? <Notice>{error.message}</Notice> : null}
      {data?.status === 'WAITING' ? (
        <Card>
          <View style={{ flexDirection: 'row', justifyContent: 'space-between' }}>
            <View>
              <Muted>Your position</Muted>
              <Text style={{ fontSize: 28, fontWeight: '700', color: colors.navy }}>{(data.ahead + 1).toLocaleString('en-IN')}</Text>
            </View>
            <View style={{ alignItems: 'flex-end' }}>
              <Muted>Estimated wait</Muted>
              <Text style={{ fontSize: 18, fontWeight: '700', color: colors.ink }}>{wait(data.etaSeconds)}</Text>
            </View>
          </View>
        </Card>
      ) : null}
      {data?.status === 'ADMITTED' ? <Notice tone="success" title="Admitted">Taking you back to complete your booking…</Notice> : null}
      {error ? <Button title="Try again" variant="secondary" onPress={() => reload()} /> : null}
      <Button title="Leave the queue" variant="secondary" onPress={() => navigation.popToTop()} style={{ marginTop: space(3) }} />
    </Screen>
  )
}

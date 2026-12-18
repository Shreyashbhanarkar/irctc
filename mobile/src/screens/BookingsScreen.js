import { useCallback } from 'react'
import { FlatList, Pressable, Text, View } from 'react-native'
import { useFocusEffect } from '@react-navigation/native'
import { api } from '../api'
import { useAuth } from '../auth'
import { STATUS, ticketStatus } from '../domain'
import { dayLabel, rupees, time } from '../format'
import { colors, space } from '../theme'
import { Badge, Button, Card, H1, Loading, Muted, Notice, Screen } from '../ui'
import { useLoad } from '../useLoad'

export default function BookingsScreen({ navigation }) {
  const { user } = useAuth()
  const { data, error, loading, reload } = useLoad(() => api('/api/bookings', { auth: true }), [user?.id], { enabled: !!user })

  useFocusEffect(
    useCallback(() => {
      if (user) reload(true)
    }, [user, reload]),
  )

  if (!user)
    return (
      <Screen>
        <H1>My bookings</H1>
        <Muted style={{ marginBottom: space(4) }}>Sign in to see your tickets, pay for held bookings and cancel.</Muted>
        <Button title="Sign in" onPress={() => navigation.navigate('Login')} />
        <Button title="Create an account" variant="secondary" style={{ marginTop: space(2) }} onPress={() => navigation.navigate('Register')} />
      </Screen>
    )
  if (loading && !data) return <Loading />

  return (
    <FlatList
      style={{ backgroundColor: colors.bg }}
      contentContainerStyle={{ padding: space(4) }}
      data={data ?? []}
      keyExtractor={(b) => b.pnr}
      refreshing={loading}
      onRefresh={() => reload()}
      ListHeaderComponent={error ? <Notice>{error.message}</Notice> : null}
      ListEmptyComponent={<Notice tone="info" title="No bookings yet">Search for a train to book your first ticket.</Notice>}
      renderItem={({ item: b }) => {
        const s = STATUS[ticketStatus(b)] ?? { label: b.status, tone: 'neutral' }
        return (
          <Pressable onPress={() => navigation.navigate('Booking', { pnr: b.pnr })}>
            <Card>
              <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' }}>
                <Text style={{ fontWeight: '700', color: colors.ink, letterSpacing: 0.5 }}>PNR {b.pnr}</Text>
                <Badge label={s.label} tone={s.tone} />
              </View>
              <Text style={{ fontWeight: '600', color: colors.ink, marginTop: space(2) }} numberOfLines={1}>
                {b.trainNumber} {b.trainName}
              </Text>
              <Muted>
                {b.from.code} {time(b.departure)} → {b.to.code} {time(b.arrival)} · {dayLabel(b.departure)}
              </Muted>
              <Muted style={{ marginTop: 2 }}>
                {b.class} · {b.passengers.length} {b.passengers.length === 1 ? 'passenger' : 'passengers'} · {rupees(b.fare.total)}
              </Muted>
            </Card>
          </Pressable>
        )
      }}
    />
  )
}

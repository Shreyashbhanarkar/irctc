import { FlatList, Pressable, StyleSheet, Text, View } from 'react-native'
import { api, query } from '../api'
import { dayLabel, duration, rupees, time } from '../format'
import { colors, space } from '../theme'
import { Badge, Button, Card, Loading, Muted, Notice } from '../ui'
import { useLoad } from '../useLoad'

export default function ResultsScreen({ route, navigation }) {
  const { from, to, date } = route.params
  const travelClass = route.params.class
  const { data, error, loading, reload } = useLoad(
    () => api(`/api/trains/search${query({ from, to, date, class: travelClass })}`),
    [from, to, date, travelClass],
  )

  if (loading && !data) return <Loading label="Finding trains…" />
  if (error)
    return (
      <View style={{ padding: space(4) }}>
        <Notice title="Couldn’t load trains">{error.message}</Notice>
        <Button title="Try again" variant="secondary" onPress={() => reload()} />
      </View>
    )

  const trains = data.trains
  return (
    <FlatList
      style={{ backgroundColor: colors.bg }}
      contentContainerStyle={{ padding: space(4) }}
      data={trains}
      keyExtractor={(t) => t.number}
      refreshing={loading}
      onRefresh={() => reload()}
      ListHeaderComponent={
        <View style={{ marginBottom: space(3) }}>
          <Text style={{ fontSize: 18, fontWeight: '700', color: colors.ink }}>
            {data.from.name} → {data.to.name}
          </Text>
          <Muted>
            {dayLabel(date)} · {trains.length} {trains.length === 1 ? 'train' : 'trains'}
          </Muted>
        </View>
      }
      ListEmptyComponent={<Notice tone="info" title="No trains on this date">Try another date or nearby stations.</Notice>}
      renderItem={({ item }) => <TrainCard train={item} onClass={(c) => navigation.navigate('Train', { train: item.number, name: item.name, date, from: item.from.code, to: item.to.code, class: c.code })} />}
    />
  )
}

function TrainCard({ train, onClass }) {
  return (
    <Card>
      <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start' }}>
        <View style={{ flex: 1, paddingRight: space(2) }}>
          <Text style={styles.name} numberOfLines={2}>
            {train.name}
          </Text>
          <Muted>#{train.number}</Muted>
        </View>
        <Badge label={train.type} tone="info" />
      </View>
      <View style={styles.times}>
        <View>
          <Text style={styles.time}>{time(train.departure)}</Text>
          <Muted>{train.from.code}</Muted>
        </View>
        <View style={{ alignItems: 'center', flex: 1 }}>
          <Muted style={{ fontSize: 13 }}>{duration(train.durationMinutes)}</Muted>
          <View style={styles.line} />
          <Muted style={{ fontSize: 12 }}>{train.distanceKm} km</Muted>
        </View>
        <View style={{ alignItems: 'flex-end' }}>
          <Text style={styles.time}>{time(train.arrival)}</Text>
          <Muted>{train.to.code}</Muted>
        </View>
      </View>
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', marginHorizontal: -4 }}>
        {train.classes.map((c) => (
          <Pressable key={c.code} onPress={() => onClass(c)} style={({ pressed }) => [styles.cls, pressed && { backgroundColor: colors.navySoft }]}>
            <Text style={styles.clsCode}>{c.code}</Text>
            <Text style={styles.clsFare}>{rupees(c.fare)}</Text>
          </Pressable>
        ))}
      </View>
    </Card>
  )
}

const styles = StyleSheet.create({
  name: { fontSize: 16, fontWeight: '700', color: colors.ink },
  times: { flexDirection: 'row', alignItems: 'center', marginVertical: space(3) },
  time: { fontSize: 20, fontWeight: '700', color: colors.ink },
  line: { height: 1, backgroundColor: colors.line, alignSelf: 'stretch', marginHorizontal: space(3), marginVertical: 4 },
  cls: { borderWidth: 1, borderColor: colors.line, borderRadius: 8, paddingVertical: space(2), paddingHorizontal: space(3), margin: 4, minWidth: 72 },
  clsCode: { fontWeight: '700', color: colors.navy },
  clsFare: { color: colors.text, fontSize: 13, marginTop: 2 },
})

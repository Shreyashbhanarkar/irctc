import { useEffect, useMemo, useState } from 'react'
import { FlatList, Image, Modal, Pressable, ScrollView, StyleSheet, Text, TextInput, View } from 'react-native'
import { LinearGradient } from 'expo-linear-gradient'
import { Ionicons } from '@expo/vector-icons'
import { useSafeAreaInsets } from 'react-native-safe-area-context'
import { api, query } from '../api'
import { CLASSES } from '../domain'
import { dayLabel, isoDate } from '../format'
import { colors, space } from '../theme'
import { Button, Card, Chip, Label, Muted, Notice } from '../ui'

const FEATURES = [
  ['pulse', 'Live availability', 'Seats, RAC and waitlist per quota.'],
  ['people', 'Fair Tatkal queue', 'A virtual waiting room at opening time.'],
  ['shield-checkmark', 'Secure payments', 'UPI, cards and net banking via Razorpay.'],
  ['refresh-circle', 'Automatic refunds', 'Cancel any passenger, refund goes back.'],
]

export default function SearchScreen({ navigation }) {
  const insets = useSafeAreaInsets()
  const [from, setFrom] = useState(null)
  const [to, setTo] = useState(null)
  const [picking, setPicking] = useState(null)
  const [travelClass, setTravelClass] = useState('')
  const days = useMemo(() => Array.from({ length: 60 }, (_, i) => isoDate(new Date(Date.now() + i * 86400000))), [])
  const [date, setDate] = useState(days[1])
  const [error, setError] = useState(null)

  function search() {
    if (!from || !to) return setError('Choose both stations.')
    if (from.code === to.code) return setError('From and To must be different stations.')
    setError(null)
    navigation.navigate('Results', { from: from.code, to: to.code, date, class: travelClass, title: `${from.code} → ${to.code}` })
  }

  return (
    <ScrollView style={{ flex: 1, backgroundColor: colors.bg }} keyboardShouldPersistTaps="handled">
      <LinearGradient colors={['#24508f', colors.navy, '#132a4e']} start={{ x: 0, y: 0 }} end={{ x: 1, y: 1 }} style={[styles.hero, { paddingTop: insets.top + space(5) }]}>
        <View style={styles.brandRow}>
          <Image source={require('../../assets/icon.png')} style={styles.logo} />
          <Text style={styles.brand}>RailBook</Text>
        </View>
        <Text style={styles.eyebrow}>INDIAN RAILWAYS RESERVATIONS</Text>
        <Text style={styles.heroTitle}>Where to next?</Text>
        <Text style={styles.heroText}>Live availability, a fair Tatkal queue and instant refunds.</Text>
      </LinearGradient>
      <View style={{ paddingHorizontal: space(4), marginTop: -space(10) }}>
        <Card style={{ padding: space(4) }}>
          <StationButton label="From" station={from} onPress={() => setPicking('from')} />
          <Pressable
            accessibilityLabel="Swap stations"
            style={styles.swap}
            onPress={() => {
              setFrom(to)
              setTo(from)
            }}
          >
            <Ionicons name="swap-vertical" size={18} color={colors.navy} />
          </Pressable>
          <StationButton label="To" station={to} onPress={() => setPicking('to')} />

          <Label>Date of journey</Label>
          <ScrollView horizontal showsHorizontalScrollIndicator={false} style={{ marginBottom: space(3) }}>
            {days.map((d, i) => (
              <Chip key={d} label={i === 0 ? 'Today' : i === 1 ? 'Tomorrow' : dayLabel(d)} selected={d === date} onPress={() => setDate(d)} />
            ))}
          </ScrollView>

          <Label>Class</Label>
          <ScrollView horizontal showsHorizontalScrollIndicator={false} style={{ marginBottom: space(3) }}>
            {CLASSES.map((c) => (
              <Chip key={c.code || 'all'} label={c.code ? `${c.code} · ${c.name}` : c.name} selected={c.code === travelClass} onPress={() => setTravelClass(c.code)} />
            ))}
          </ScrollView>

          {error ? <Notice>{error}</Notice> : null}
          <Button title="Search trains" onPress={search} />
        </Card>

        <View style={styles.features}>
          {FEATURES.map(([icon, title, text]) => (
            <View key={title} style={styles.feature}>
              <View style={styles.featureIcon}>
                <Ionicons name={icon} size={18} color={colors.navy} />
              </View>
              <Text style={styles.featureTitle}>{title}</Text>
              <Muted style={{ fontSize: 13 }}>{text}</Muted>
            </View>
          ))}
        </View>
      </View>

      <StationPicker
        visible={picking !== null}
        title={picking === 'from' ? 'From station' : 'To station'}
        onClose={() => setPicking(null)}
        onPick={(station) => {
          if (picking === 'from') setFrom(station)
          else setTo(station)
          setPicking(null)
        }}
      />
    </ScrollView>
  )
}

function StationButton({ label, station, onPress }) {
  return (
    <Pressable onPress={onPress} style={styles.station} accessibilityRole="button">
      <Text style={styles.stationLabel}>{label}</Text>
      {station ? (
        <Text style={styles.stationValue} numberOfLines={1}>
          {station.name} <Text style={{ color: colors.muted, fontWeight: '600' }}>{station.code}</Text>
        </Text>
      ) : (
        <Text style={[styles.stationValue, { color: '#9ca3af', fontWeight: '500' }]}>Station or city</Text>
      )}
    </Pressable>
  )
}

function StationPicker({ visible, title, onClose, onPick }) {
  const insets = useSafeAreaInsets()
  const [term, setTerm] = useState('')
  const [results, setResults] = useState([])
  const [error, setError] = useState(null)

  useEffect(() => {
    if (!visible) return undefined
    const text = term.trim()
    if (text.length < 2) {
      setResults([])
      return undefined
    }
    const id = setTimeout(() => {
      api(`/api/stations${query({ q: text, limit: 12 })}`)
        .then((r) => {
          setResults(r)
          setError(null)
        })
        .catch((e) => setError(e.message))
    }, 200)
    return () => clearTimeout(id)
  }, [term, visible])

  return (
    <Modal visible={visible} animationType="slide" onRequestClose={onClose} onShow={() => setTerm('')}>
      <View style={{ flex: 1, backgroundColor: '#fff', paddingTop: insets.top }}>
        <View style={styles.pickerHeader}>
          <Text style={{ fontSize: 17, fontWeight: '700', color: colors.ink }}>{title}</Text>
          <Text onPress={onClose} style={{ color: colors.navy, fontWeight: '600', fontSize: 16 }}>
            Close
          </Text>
        </View>
        <TextInput autoFocus value={term} onChangeText={setTerm} placeholder="Type a station name or code" placeholderTextColor="#9ca3af" style={styles.pickerInput} autoCapitalize="none" />
        {error ? <View style={{ paddingHorizontal: space(4) }}><Notice>{error}</Notice></View> : null}
        <FlatList
          keyboardShouldPersistTaps="handled"
          data={results}
          keyExtractor={(s) => s.code}
          ListEmptyComponent={<Muted style={{ padding: space(4) }}>{term.trim().length < 2 ? 'Type at least 2 letters.' : 'No matching stations.'}</Muted>}
          renderItem={({ item }) => (
            <Pressable onPress={() => onPick(item)} style={({ pressed }) => [styles.pickerRow, pressed && { backgroundColor: colors.navySoft }]}>
              <View style={{ flex: 1 }}>
                <Text style={{ fontSize: 16, color: colors.ink, fontWeight: '600' }}>{item.name}</Text>
                <Muted>{item.city}</Muted>
              </View>
              <Text style={styles.code}>{item.code}</Text>
            </Pressable>
          )}
        />
      </View>
    </Modal>
  )
}

const styles = StyleSheet.create({
  hero: { paddingHorizontal: space(5), paddingBottom: space(16) },
  brandRow: { flexDirection: 'row', alignItems: 'center', marginBottom: space(6) },
  logo: { width: 32, height: 32, borderRadius: 8, marginRight: space(2), borderWidth: 1, borderColor: 'rgba(255,255,255,0.25)' },
  brand: { color: '#fff', fontWeight: '800', fontSize: 18, letterSpacing: -0.3 },
  eyebrow: { color: colors.amber, fontWeight: '700', letterSpacing: 1.2, fontSize: 11, marginBottom: space(2) },
  heroTitle: { color: '#fff', fontSize: 32, fontWeight: '800', letterSpacing: -0.8 },
  heroText: { color: '#d6e0ef', fontSize: 15, marginTop: space(2) },
  station: { borderWidth: 1, borderColor: '#d1d5db', borderRadius: 10, paddingHorizontal: space(3), paddingVertical: space(2), marginBottom: space(3) },
  stationLabel: { fontSize: 12, color: colors.muted, fontWeight: '600' },
  stationValue: { fontSize: 17, color: colors.ink, fontWeight: '700', marginTop: 2 },
  swap: {
    position: 'absolute',
    right: space(7),
    top: space(13),
    zIndex: 2,
    width: 36,
    height: 36,
    borderRadius: 18,
    backgroundColor: '#fff',
    borderWidth: 1,
    borderColor: colors.line,
    alignItems: 'center',
    justifyContent: 'center',
  },
  features: { flexDirection: 'row', flexWrap: 'wrap', justifyContent: 'space-between', marginTop: space(2) },
  featureIcon: { width: 32, height: 32, borderRadius: 10, backgroundColor: colors.navySoft, alignItems: 'center', justifyContent: 'center', marginBottom: space(2) },
  feature: { width: '48%', backgroundColor: '#fff', borderRadius: 14, padding: space(3), marginBottom: space(3), borderWidth: StyleSheet.hairlineWidth, borderColor: colors.line },
  featureTitle: { fontWeight: '700', color: colors.ink, marginBottom: 4 },
  pickerHeader: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', padding: space(4) },
  pickerInput: { marginHorizontal: space(4), marginBottom: space(2), minHeight: 48, borderWidth: 1, borderColor: '#d1d5db', borderRadius: 10, paddingHorizontal: space(3), fontSize: 16, color: colors.ink },
  pickerRow: { flexDirection: 'row', alignItems: 'center', paddingHorizontal: space(4), paddingVertical: space(3), borderBottomWidth: StyleSheet.hairlineWidth, borderColor: colors.line },
  code: { fontWeight: '700', color: colors.navy, backgroundColor: colors.navySoft, paddingHorizontal: 8, paddingVertical: 3, borderRadius: 6, overflow: 'hidden' },
})

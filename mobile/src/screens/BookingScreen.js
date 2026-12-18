import { useCallback, useEffect, useState } from 'react'
import { Alert, Text, View } from 'react-native'
import { useFocusEffect } from '@react-navigation/native'
import { api } from '../api'
import { berthLabel, isActivePassenger, QUOTAS, STATUS, statusLabel, ticketStatus } from '../domain'
import { countdown, dayLabel, istInstant, rupees, secondsUntil, time } from '../format'
import { colors, space } from '../theme'
import { Badge, Button, Card, Chip, Divider, H2, KeyValue, Loading, Muted, Notice, Screen } from '../ui'
import { useLoad } from '../useLoad'

export default function BookingScreen({ route, navigation }) {
  const { pnr } = route.params
  const [paying, setPaying] = useState(route.params.paid ?? false)
  const { data: booking, error, loading, reload } = useLoad(() => api(`/api/bookings/${pnr}`, { auth: true }), [pnr], {
    poll: (b) => b.status === 'PENDING_PAYMENT' && paying,
    interval: 1500,
  })

  useEffect(() => {
    if (route.params.paid) setPaying(true)
  }, [route.params.paid])

  useFocusEffect(
    useCallback(() => {
      reload(true)
    }, [reload]),
  )

  if (loading && !booking) return <Loading />
  if (error && !booking)
    return (
      <Screen>
        <Notice title={error.status === 404 ? 'Booking not found' : 'Couldn’t load this booking'}>{error.message}</Notice>
        <Button title="Try again" variant="secondary" onPress={() => reload()} />
      </Screen>
    )

  const status = STATUS[ticketStatus(booking)] ?? { label: booking.status, tone: 'neutral' }
  const pending = booking.status === 'PENDING_PAYMENT'

  return (
    <Screen>
      <Card>
        <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' }}>
          <View>
            <Muted style={{ fontSize: 12 }}>PNR</Muted>
            <Text style={{ fontSize: 22, fontWeight: '700', color: colors.ink, letterSpacing: 1 }}>{booking.pnr}</Text>
          </View>
          <Badge label={status.label} tone={status.tone} />
        </View>
        <Divider />
        <H2>{booking.trainName}</H2>
        <Muted>
          #{booking.trainNumber} · {booking.class} · {QUOTAS[booking.quota] ?? booking.quota}
        </Muted>
        <View style={{ flexDirection: 'row', justifyContent: 'space-between', marginTop: space(3) }}>
          <View>
            <Text style={{ fontSize: 18, fontWeight: '700', color: colors.ink }}>{time(booking.departure)}</Text>
            <Muted>{booking.from.name}</Muted>
            <Muted style={{ fontSize: 12 }}>{dayLabel(booking.departure)}</Muted>
          </View>
          <View style={{ alignItems: 'flex-end' }}>
            <Text style={{ fontSize: 18, fontWeight: '700', color: colors.ink }}>{time(booking.arrival)}</Text>
            <Muted>{booking.to.name}</Muted>
            <Muted style={{ fontSize: 12 }}>{dayLabel(booking.arrival)}</Muted>
          </View>
        </View>
      </Card>

      {pending ? <PayCard booking={booking} paying={paying} onPaying={setPaying} navigation={navigation} reload={reload} /> : null}

      <Card>
        <Text style={{ fontWeight: '700', color: colors.ink, marginBottom: space(2) }}>Passengers</Text>
        {booking.passengers.map((p) => (
          <View key={p.number} style={{ flexDirection: 'row', justifyContent: 'space-between', paddingVertical: space(2), borderTopWidth: p.number > 1 ? 1 : 0, borderColor: colors.line }}>
            <View style={{ flex: 1 }}>
              <Text style={{ color: colors.ink, fontWeight: '600' }}>
                {p.number}. {p.name}
              </Text>
              <Muted style={{ fontSize: 13 }}>
                {p.age} · {p.gender} · {berthLabel(p)}
              </Muted>
            </View>
            <View style={{ alignItems: 'flex-end' }}>
              <Text style={{ fontWeight: '700', color: p.status === 'CNF' ? colors.success : p.status === 'CAN' ? colors.muted : colors.warning }}>{statusLabel(p.status, p.position)}</Text>
              <Muted style={{ fontSize: 12 }}>Booked {statusLabel(p.bookedStatus, p.bookedPosition)}</Muted>
            </View>
          </View>
        ))}
      </Card>

      <Card>
        <View style={{ flexDirection: 'row', flexWrap: 'wrap' }}>
          <KeyValue label={booking.status === 'CONFIRMED' || booking.status === 'CANCELLED' ? 'Fare paid' : 'Fare'} value={rupees(booking.fare.total)} />
          {booking.fare.tatkalCharge ? <KeyValue label="Tatkal charge" value={rupees(booking.fare.tatkalCharge)} /> : null}
          {booking.refundedAmount ? <KeyValue label="Refunded" value={rupees(booking.refundedAmount)} /> : null}
          <KeyValue label="Distance" value={`${booking.distanceKm} km`} />
          {booking.bookedAt ? <KeyValue label="Booked" value={istInstant(booking.bookedAt)} /> : null}
        </View>
      </Card>

      {booking.status === 'CONFIRMED' && booking.passengers.some(isActivePassenger) ? <CancelCard booking={booking} reload={reload} /> : null}
    </Screen>
  )
}

function PayCard({ booking, paying, onPaying, navigation, reload }) {
  const [left, setLeft] = useState(booking.holdExpiresAt ? secondsUntil(booking.holdExpiresAt) : null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(null)

  useEffect(() => {
    if (!booking.holdExpiresAt) return undefined
    const id = setInterval(() => {
      const s = secondsUntil(booking.holdExpiresAt)
      setLeft(s)
      if (s === 0) reload(true)
    }, 1000)
    return () => clearInterval(id)
  }, [booking.holdExpiresAt, reload])

  if (paying)
    return (
      <Notice tone="info" title="Confirming your payment…">
        This usually takes a few seconds. Your ticket updates here automatically.
      </Notice>
    )

  async function pay() {
    setBusy(true)
    setError(null)
    try {
      const payment = await api('/api/payments', { method: 'POST', auth: true, body: { pnr: booking.pnr } })
      if (payment.provider === 'razorpay') {
        navigation.navigate('Pay', { payment, pnr: booking.pnr })
      } else {
        await mockPay(payment)
        onPaying(true)
        reload(true)
      }
    } catch (e) {
      if (e.status === 409) reload(true)
      setError(e.message)
    } finally {
      setBusy(false)
    }
  }

  function mockPay(payment) {
    const orderId = payment.checkoutUrl?.split('/').pop()
    return new Promise((resolve, reject) => {
      Alert.alert('Test payment', `Pay ${rupees(payment.amount)} with the test gateway?`, [
        { text: 'Cancel', style: 'cancel', onPress: () => reject(new Error('Payment cancelled.')) },
        {
          text: 'Pay',
          onPress: () =>
            api(`/api/mock-gateway/orders/${encodeURIComponent(orderId)}/pay`, { method: 'POST', body: { outcome: 'success', method: 'upi' } }).then(resolve, reject),
        },
      ])
    })
  }

  function release() {
    Alert.alert('Cancel this booking?', 'Your held seats are released. Nothing has been charged.', [
      { text: 'Keep booking', style: 'cancel' },
      {
        text: 'Cancel booking',
        style: 'destructive',
        onPress: () =>
          api(`/api/bookings/${booking.pnr}/release`, { method: 'POST', auth: true })
            .then(() => reload(true))
            .catch((e) => setError(e.message)),
      },
    ])
  }

  return (
    <Card style={{ borderColor: colors.navy, borderWidth: 1 }}>
      <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' }}>
        <View>
          <Muted>Amount due</Muted>
          <Text style={{ fontSize: 24, fontWeight: '700', color: colors.ink }}>{rupees(booking.fare.total)}</Text>
        </View>
        {left !== null ? (
          <View style={{ alignItems: 'flex-end' }}>
            <Muted>Pay within</Muted>
            <Text style={{ fontSize: 20, fontWeight: '700', color: left < 120 ? colors.danger : colors.navy }}>{countdown(left)}</Text>
          </View>
        ) : null}
      </View>
      <Muted style={{ fontSize: 13, marginVertical: space(3) }}>Pay securely with UPI, cards or net banking. Payments are processed by Razorpay.</Muted>
      {error ? <Notice>{error}</Notice> : null}
      <Button title={`Pay ${rupees(booking.fare.total)}`} onPress={pay} loading={busy} disabled={left === 0} />
      <Button title="Cancel booking" variant="danger" onPress={release} style={{ marginTop: space(2) }} small />
    </Card>
  )
}

function CancelCard({ booking, reload }) {
  const active = booking.passengers.filter(isActivePassenger)
  const [selected, setSelected] = useState([])
  const [quote, setQuote] = useState(null)
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    setQuote(null)
    if (!selected.length) return
    const qs = selected.map((n) => `passengers=${n}`).join('&')
    api(`/api/bookings/${booking.pnr}/cancellation?${qs}`, { auth: true })
      .then(setQuote)
      .catch((e) => setError(e.message))
  }, [selected, booking.pnr])

  const toggle = (n) => setSelected((s) => (s.includes(n) ? s.filter((x) => x !== n) : [...s, n].sort()))

  function confirm() {
    Alert.alert('Cancel tickets?', quote ? `Refund ${rupees(quote.refund)} after a ${rupees(quote.charge)} charge.` : 'Cancel the selected passengers?', [
      { text: 'Keep', style: 'cancel' },
      {
        text: 'Cancel tickets',
        style: 'destructive',
        onPress: async () => {
          setBusy(true)
          try {
            await api(`/api/bookings/${booking.pnr}/cancel`, { method: 'POST', auth: true, body: { passengers: selected } })
            setSelected([])
            reload(true)
          } catch (e) {
            setError(e.message)
          } finally {
            setBusy(false)
          }
        },
      },
    ])
  }

  return (
    <Card>
      <Text style={{ fontWeight: '700', color: colors.ink }}>Cancel tickets</Text>
      <Muted style={{ fontSize: 13, marginBottom: space(3) }}>Choose passengers to cancel. The refund goes back to your payment method.</Muted>
      <View style={{ flexDirection: 'row', flexWrap: 'wrap' }}>
        {active.map((p) => (
          <Chip key={p.number} label={`${p.number}. ${p.name}`} selected={selected.includes(p.number)} onPress={() => toggle(p.number)} />
        ))}
      </View>
      {quote ? (
        <Muted style={{ marginBottom: space(3) }}>
          Charge {rupees(quote.charge)} · Refund <Text style={{ color: colors.success, fontWeight: '700' }}>{rupees(quote.refund)}</Text>
        </Muted>
      ) : null}
      {error ? <Notice>{error}</Notice> : null}
      <Button title="Cancel selected" variant="danger" small disabled={!selected.length} loading={busy} onPress={confirm} />
    </Card>
  )
}

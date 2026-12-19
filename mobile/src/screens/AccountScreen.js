import { useState } from 'react'
import { Text } from 'react-native'
import { useAuth } from '../auth'
import { DEFAULT_SERVER, saveServerUrl, serverUrl } from '../config'
import { colors, space } from '../theme'
import { Button, Card, Divider, Field, H1, KeyValue, Muted, Notice, Screen } from '../ui'

export default function AccountScreen({ navigation }) {
  const { user, logout } = useAuth()
  const [server, setServer] = useState(serverUrl())
  const [message, setMessage] = useState(null)

  async function save(url) {
    try {
      const saved = await saveServerUrl(url)
      setServer(saved)
      await logout()
      setMessage({ tone: 'success', text: 'Server saved. Sign in again on this server.' })
    } catch (e) {
      setMessage({ tone: 'danger', text: e.message })
    }
  }

  return (
    <Screen>
      <H1>Account</H1>
      {user ? (
        <Card>
          <Text style={{ fontSize: 18, fontWeight: '700', color: colors.ink, marginBottom: space(3) }}>{user.fullName}</Text>
          <KeyValue label="Email" value={user.email} />
          <KeyValue label="Mobile" value={user.mobile} />
          {user.role === 'admin' ? <Muted>Administrator. Use the website for the admin panel.</Muted> : null}
          <Divider />
          <Button title="Sign out" variant="danger" onPress={logout} />
        </Card>
      ) : (
        <Card>
          <Muted style={{ marginBottom: space(3) }}>Sign in to book tickets and manage your bookings.</Muted>
          <Button title="Sign in" onPress={() => navigation.navigate('Login')} />
          <Button title="Create an account" variant="secondary" style={{ marginTop: space(2) }} onPress={() => navigation.navigate('Register')} />
        </Card>
      )}

      <Card>
        <Text style={{ fontWeight: '700', color: colors.ink, marginBottom: space(1) }}>Server</Text>
        <Muted style={{ fontSize: 13, marginBottom: space(3) }}>The RailBook API this app talks to. Paste the HTTPS address from the latest deploy.</Muted>
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        <Field value={server} onChangeText={setServer} autoCapitalize="none" autoCorrect={false} keyboardType="url" placeholder="https://…" />
        <Button title="Save server" small onPress={() => save(server)} disabled={server.trim() === serverUrl()} />
        {serverUrl() !== DEFAULT_SERVER ? <Button title="Reset to default" small variant="secondary" style={{ marginTop: space(2) }} onPress={() => save(DEFAULT_SERVER)} /> : null}
      </Card>
      <Card>
        <Text style={{ fontWeight: '700', color: colors.ink, marginBottom: space(2) }}>Help</Text>
        <Muted style={{ fontSize: 13, marginBottom: space(1) }}>1. Search a route and date, open a train and pick a class.</Muted>
        <Muted style={{ fontSize: 13, marginBottom: space(1) }}>2. Choose a quota, add passengers and continue to payment.</Muted>
        <Muted style={{ fontSize: 13, marginBottom: space(1) }}>3. Pay in Razorpay test mode: card 5267 3181 8797 5449, any future expiry, CVV 123, OTP 1234.</Muted>
        <Muted style={{ fontSize: 13 }}>4. Manage or cancel tickets in My bookings. Demo logins are on the Sign in screen.</Muted>
      </Card>
      <Muted style={{ textAlign: 'center', fontSize: 12 }}>RailBook 1.1.0</Muted>
    </Screen>
  )
}

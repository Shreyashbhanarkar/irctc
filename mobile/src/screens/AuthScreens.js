import { useState } from 'react'
import { Pressable, Text, View } from 'react-native'
import { Ionicons } from '@expo/vector-icons'
import { ApiError } from '../api'
import { useAuth } from '../auth'
import { Button, Card, Field, H1, Muted, Notice, Screen } from '../ui'
import { colors, space } from '../theme'
import { DEMO_ACCOUNTS, DEMO_PASSWORD } from '../demo'

export function LoginScreen({ navigation }) {
  const { login } = useAuth()
  const [form, setForm] = useState({ email: '', password: '' })
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)

  async function submit(credentials = { email: form.email.trim(), password: form.password }) {
    setBusy(true)
    setError(null)
    try {
      await login(credentials)
      navigation.goBack()
    } catch (e) {
      setError(e instanceof ApiError && e.status === 401 ? 'The email or password is incorrect.' : e.message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Screen>
      <H1>Sign in</H1>
      <Muted style={{ marginBottom: space(5) }}>Use the email and password for your RailBook account.</Muted>
      {error ? <Notice>{error}</Notice> : null}
      <Card>
        <Field label="Email" value={form.email} onChangeText={(email) => setForm({ ...form, email })} autoCapitalize="none" keyboardType="email-address" autoComplete="email" />
        <Field label="Password" value={form.password} onChangeText={(password) => setForm({ ...form, password })} secureTextEntry autoComplete="password" onSubmitEditing={() => submit()} />
        <Button title="Sign in" onPress={() => submit()} loading={busy} disabled={!form.email || !form.password} />
      </Card>
      <Text style={{ fontWeight: '700', color: colors.ink, marginTop: space(3), marginBottom: space(2) }}>Try a demo account</Text>
      <Muted style={{ fontSize: 13, marginBottom: space(3) }}>One tap to sign in. Password for all: {DEMO_PASSWORD}</Muted>
      {DEMO_ACCOUNTS.map((a) => (
        <Pressable
          key={a.email}
          disabled={busy}
          onPress={() => submit({ email: a.email, password: DEMO_PASSWORD })}
          style={({ pressed }) => [
            { flexDirection: 'row', alignItems: 'center', backgroundColor: '#fff', borderRadius: 14, padding: space(3), marginBottom: space(2), borderWidth: 1, borderColor: colors.line },
            pressed && { backgroundColor: colors.navySoft },
          ]}
        >
          <View style={{ width: 38, height: 38, borderRadius: 19, backgroundColor: colors.navySoft, alignItems: 'center', justifyContent: 'center', marginRight: space(3) }}>
            <Ionicons name={a.role === 'Admin' ? 'shield-checkmark' : 'person'} size={18} color={colors.navy} />
          </View>
          <View style={{ flex: 1 }}>
            <Text style={{ fontWeight: '700', color: colors.ink }}>{a.name}</Text>
            <Muted style={{ fontSize: 12 }}>
              {a.role} · {a.email}
            </Muted>
          </View>
          <Ionicons name="chevron-forward" size={18} color={colors.muted} />
        </Pressable>
      ))}
      <Text style={{ textAlign: 'center', color: colors.muted, marginTop: space(3) }}>
        New to RailBook?{' '}
        <Text style={{ color: colors.navy, fontWeight: '700' }} onPress={() => navigation.replace('Register')}>
          Create an account
        </Text>
      </Text>
    </Screen>
  )
}

export function RegisterScreen({ navigation }) {
  const { register } = useAuth()
  const [form, setForm] = useState({ fullName: '', email: '', mobile: '', password: '' })
  const [errors, setErrors] = useState({})
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)
  const set = (key) => (value) => setForm({ ...form, [key]: value })

  async function submit() {
    setBusy(true)
    setError(null)
    setErrors({})
    try {
      await register({ ...form, fullName: form.fullName.trim(), email: form.email.trim() })
      navigation.goBack()
    } catch (e) {
      if (e instanceof ApiError && e.code === 'email_taken') setErrors({ email: e.message })
      else if (e instanceof ApiError && e.code === 'mobile_taken') setErrors({ mobile: e.message })
      else if (e instanceof ApiError && Object.keys(e.fieldErrors).length) setErrors(e.fieldErrors)
      else setError(e.message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Screen>
      <H1>Create your account</H1>
      <Muted style={{ marginBottom: space(5) }}>Book tickets, track PNRs and manage cancellations.</Muted>
      {error ? <Notice>{error}</Notice> : null}
      <Card>
        <Field label="Full name" hint="As shown on your photo ID." value={form.fullName} onChangeText={set('fullName')} error={errors.fullName} autoComplete="name" />
        <Field label="Email" value={form.email} onChangeText={set('email')} error={errors.email} autoCapitalize="none" keyboardType="email-address" />
        <Field label="Mobile number" hint="10 digits, without +91." value={form.mobile} onChangeText={set('mobile')} error={errors.mobile} keyboardType="phone-pad" maxLength={10} />
        <Field label="Password" hint="At least 8 characters, with a letter and a number." value={form.password} onChangeText={set('password')} error={errors.password} secureTextEntry />
        <Button title="Create account" onPress={submit} loading={busy} />
      </Card>
      <Text style={{ textAlign: 'center', color: colors.muted, marginTop: space(3) }}>
        Already registered?{' '}
        <Text style={{ color: colors.navy, fontWeight: '700' }} onPress={() => navigation.replace('Login')}>
          Sign in
        </Text>
      </Text>
    </Screen>
  )
}

import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, TextInput, View } from 'react-native'
import { useSafeAreaInsets } from 'react-native-safe-area-context'
import { colors, radius, shadow, space } from './theme'

export function Screen({ children, scroll = true, padded = true, style }) {
  const insets = useSafeAreaInsets()
  const inner = [padded && { padding: space(4) }, { paddingBottom: space(4) + insets.bottom }, style]
  if (!scroll) return <View style={[styles.screen, ...inner]}>{children}</View>
  return (
    <ScrollView style={styles.screen} contentContainerStyle={inner} keyboardShouldPersistTaps="handled">
      {children}
    </ScrollView>
  )
}

export function Card({ children, style }) {
  return <View style={[styles.card, style]}>{children}</View>
}

export function H1({ children, style }) {
  return <Text style={[styles.h1, style]}>{children}</Text>
}

export function H2({ children, style }) {
  return <Text style={[styles.h2, style]}>{children}</Text>
}

export function Muted({ children, style, numberOfLines }) {
  return (
    <Text style={[styles.muted, style]} numberOfLines={numberOfLines}>
      {children}
    </Text>
  )
}

export function Label({ children }) {
  return <Text style={styles.label}>{children}</Text>
}

export function Button({ title, onPress, variant = 'primary', disabled, loading, style, small }) {
  const v = VARIANTS[variant]
  return (
    <Pressable
      accessibilityRole="button"
      onPress={onPress}
      disabled={disabled || loading}
      style={({ pressed }) => [
        styles.button,
        small && styles.buttonSmall,
        { backgroundColor: v.bg, borderColor: v.border },
        (disabled || loading) && { opacity: 0.55 },
        pressed && { opacity: 0.85 },
        style,
      ]}
    >
      {loading ? <ActivityIndicator color={v.fg} /> : <Text style={[styles.buttonText, small && { fontSize: 14 }, { color: v.fg }]}>{title}</Text>}
    </Pressable>
  )
}

const VARIANTS = {
  primary: { bg: colors.navy, fg: '#fff', border: colors.navy },
  secondary: { bg: '#fff', fg: colors.navy, border: colors.line },
  danger: { bg: '#fff', fg: colors.danger, border: '#f3c4bf' },
}

export function Field({ label, error, hint, ...props }) {
  return (
    <View style={{ marginBottom: space(4) }}>
      {label ? <Label>{label}</Label> : null}
      <TextInput
        placeholderTextColor="#9ca3af"
        style={[styles.input, error && { borderColor: colors.danger }]}
        {...props}
      />
      {error ? <Text style={styles.error}>{error}</Text> : hint ? <Muted style={{ marginTop: 4, fontSize: 13 }}>{hint}</Muted> : null}
    </View>
  )
}

export function Chip({ label, selected, onPress, style }) {
  return (
    <Pressable
      onPress={onPress}
      style={[styles.chip, selected && { backgroundColor: colors.navy, borderColor: colors.navy }, style]}
    >
      <Text style={[styles.chipText, selected && { color: '#fff' }]}>{label}</Text>
    </Pressable>
  )
}

const TONES = {
  success: [colors.successBg, colors.success],
  warning: [colors.warningBg, colors.warning],
  danger: [colors.dangerBg, colors.danger],
  neutral: ['#f3f4f6', colors.muted],
  info: [colors.navySoft, colors.navy],
}

export function Badge({ label, tone = 'neutral' }) {
  const [bg, fg] = TONES[tone] ?? TONES.neutral
  return (
    <View style={[styles.badge, { backgroundColor: bg }]}>
      <Text style={[styles.badgeText, { color: fg }]}>{label}</Text>
    </View>
  )
}

export function Notice({ tone = 'danger', title, children }) {
  const [bg, fg] = TONES[tone] ?? TONES.neutral
  return (
    <View style={[styles.notice, { backgroundColor: bg }]}>
      {title ? <Text style={{ color: fg, fontWeight: '700', marginBottom: 2 }}>{title}</Text> : null}
      {children ? <Text style={{ color: fg }}>{children}</Text> : null}
    </View>
  )
}

export function Loading({ label = 'Loading…' }) {
  return (
    <View style={styles.center}>
      <ActivityIndicator color={colors.navy} />
      <Muted style={{ marginTop: space(2) }}>{label}</Muted>
    </View>
  )
}

export function Row({ children, style }) {
  return <View style={[styles.row, style]}>{children}</View>
}

export function KeyValue({ label, value }) {
  return (
    <View style={styles.kv}>
      <Muted style={{ fontSize: 13 }}>{label}</Muted>
      <Text style={styles.kvValue}>{value}</Text>
    </View>
  )
}

export function Divider() {
  return <View style={styles.divider} />
}

export const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.bg },
  card: {
    backgroundColor: colors.card,
    borderRadius: radius.lg,
    borderWidth: StyleSheet.hairlineWidth,
    borderColor: colors.line,
    padding: space(4),
    marginBottom: space(3),
    ...shadow,
  },
  h1: { fontSize: 26, fontWeight: '800', color: colors.ink, marginBottom: space(1), letterSpacing: -0.5 },
  h2: { fontSize: 17, fontWeight: '700', color: colors.ink },
  muted: { color: colors.muted, fontSize: 14 },
  label: { fontSize: 13, fontWeight: '600', color: colors.text, marginBottom: 6 },
  button: {
    minHeight: 50,
    borderRadius: radius.md,
    borderWidth: 1,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: space(4),
  },
  buttonSmall: { minHeight: 38, paddingHorizontal: space(3) },
  buttonText: { fontSize: 16, fontWeight: '600' },
  input: {
    minHeight: 50,
    borderWidth: 1,
    borderColor: '#d1d5db',
    borderRadius: radius.md,
    paddingHorizontal: space(3),
    fontSize: 16,
    color: colors.ink,
    backgroundColor: '#fff',
  },
  error: { color: colors.danger, marginTop: 4, fontSize: 13 },
  chip: {
    paddingHorizontal: space(3),
    paddingVertical: space(2),
    borderRadius: 999,
    borderWidth: 1,
    borderColor: colors.line,
    backgroundColor: '#fff',
    marginRight: space(2),
    marginBottom: space(2),
  },
  chipText: { color: colors.text, fontWeight: '600', fontSize: 14 },
  badge: { alignSelf: 'flex-start', borderRadius: 6, paddingHorizontal: 8, paddingVertical: 3 },
  badgeText: { fontSize: 12, fontWeight: '700' },
  notice: { borderRadius: radius.md, padding: space(3), marginBottom: space(3) },
  center: { flex: 1, alignItems: 'center', justifyContent: 'center', padding: space(8) },
  row: { flexDirection: 'row', alignItems: 'center' },
  kv: { flex: 1, minWidth: '45%', marginBottom: space(3) },
  kvValue: { color: colors.ink, fontSize: 15, fontWeight: '600', marginTop: 2 },
  divider: { height: StyleSheet.hairlineWidth, backgroundColor: colors.line, marginVertical: space(3) },
})

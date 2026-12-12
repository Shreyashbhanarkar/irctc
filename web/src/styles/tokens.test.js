import { describe, expect, it } from 'vitest'
import { readFileSync } from 'node:fs'
import { resolve as resolvePath } from 'node:path'

const tokens = readFileSync(resolvePath(import.meta.dirname, 'tokens.css'), 'utf8')

// Every text colour the design system pairs with a background must meet WCAG AA (4.5:1 for body text).
const hex = Object.fromEntries([...tokens.matchAll(/--([\w-]+):\s*(#[0-9a-f]{6})/gi)].map(([, name, value]) => [name, value]))
const resolve = (name) => hex[name] ?? resolve(tokens.match(new RegExp(`--${name}:\\s*var\\(--([\\w-]+)\\)`))[1])

function luminance(color) {
  const [r, g, b] = [1, 3, 5].map((i) => parseInt(color.slice(i, i + 2), 16) / 255).map((c) => (c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4))
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}

function contrast(a, b) {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x)
  return (hi + 0.05) / (lo + 0.05)
}

const backgrounds = ['color-bg', 'color-surface', 'color-surface-muted', 'gray-100']
const pairs = [
  ...['color-text', 'color-text-muted', 'color-text-subtle', 'color-primary', 'color-danger'].flatMap((text) => backgrounds.map((bg) => [text, bg])),
  ['green-700', 'green-50'],
  ['amber-700', 'amber-50'],
  ['red-600', 'red-50'],
  ['color-primary', 'color-primary-soft'],
  ['gray-0', 'color-primary'],
  ['gray-0', 'color-danger'],
]

describe('design tokens', () => {
  it.each(pairs)('%s on %s meets AA', (text, bg) => {
    expect(contrast(resolve(text), resolve(bg))).toBeGreaterThanOrEqual(4.5)
  })
})

import { beforeEach, describe, expect, it } from 'vitest'
import { admissionHeaders, clearPass, currentPass, formatWait, safeNext, savePass } from './admission.js'

describe('admission pass', () => {
  beforeEach(() => clearPass())

  it('returns a stored pass until shortly before it expires', () => {
    const now = Date.parse('2027-01-20T04:30:00Z')
    savePass('abc.def', '2027-01-20T04:40:00Z')
    expect(currentPass(now)).toBe('abc.def')
    expect(currentPass(Date.parse('2027-01-20T04:39:58Z'))).toBeNull()
  })

  it('sends no header without a pass', () => {
    expect(admissionHeaders()).toEqual({})
  })

  it('ignores corrupt storage', () => {
    sessionStorage.setItem('rb_admission', '{not json')
    expect(currentPass()).toBeNull()
  })
})

describe('safeNext', () => {
  it.each([
    ['/book?train=1', '/book?train=1'],
    ['https://evil.example', '/'],
    ['//evil.example', '/'],
    ['/\\evil.example', '/'],
    [null, '/'],
  ])('%s -> %s', (value, expected) => {
    expect(safeNext(value)).toBe(expected)
  })
})

describe('formatWait', () => {
  it.each([
    [20, 'Under a minute'],
    [150, 'About 3 min'],
    [3900, 'About 1 h 5 min'],
  ])('%i seconds', (seconds, text) => {
    expect(formatWait(seconds)).toBe(text)
  })
})

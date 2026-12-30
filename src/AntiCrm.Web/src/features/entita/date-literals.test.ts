import { describe, expect, it } from 'vitest'
import {
  dateLiteralLabel,
  dateLiteralOptions,
  isDateLiteral,
} from './date-literals'

describe('date literals', () => {
  it('espone i literal principali e le forme parametriche', () => {
    const values = dateLiteralOptions.map((option) => option.value)
    expect(values).toEqual(
      expect.arrayContaining([
        'YESTERDAY',
        'TODAY',
        'TOMORROW',
        'LAST_WEEK',
        'THIS_MONTH',
        'NEXT_QUARTER',
        'LAST_YEAR',
        'LAST_90_DAYS',
        'LAST_N_DAYS:7',
        'N_MONTHS_AGO:2',
      ])
    )
  })

  it('riconosce i token relativi senza confonderli con una data ISO', () => {
    expect(isDateLiteral('TODAY')).toBe(true)
    expect(isDateLiteral('LAST_N_DAYS:30')).toBe(true)
    expect(isDateLiteral('2026-11-04')).toBe(false)
  })

  it('traduce i literal noti e conserva quelli parametrici', () => {
    const translate = (key: string) =>
      key === 'filter.dateLiteral.today' ? 'Oggi' : key
    expect(dateLiteralLabel('TODAY', translate)).toBe('Oggi')
    expect(dateLiteralLabel('LAST_N_DAYS:30', translate)).toBe('LAST_N_DAYS:30')
  })
})

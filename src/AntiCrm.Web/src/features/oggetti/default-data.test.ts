import { describe, expect, it } from 'vitest'
import {
  etichettaFunzioneData,
  funzioniData,
  normalizzaFunzioneData,
  risolviDefault,
  valutaFunzioneData,
} from './default-data'

// mercoledì 15 ottobre 2025 (ora locale, a mezzogiorno)
const oggi = new Date(2025, 9, 15, 12, 0, 0)
const v = (f: string, d = oggi) => valutaFunzioneData(f, d)

describe('valutaFunzioneData', () => {
  it.each([
    ['TODAY', '2025-10-15'],
    ['YESTERDAY', '2025-10-14'],
    ['TOMORROW', '2025-10-16'],
    ['LAST_WEEK', '2025-10-08'],
    ['NEXT_WEEK', '2025-10-22'],
    ['LAST_MONTH', '2025-09-15'],
    ['NEXT_MONTH', '2025-11-15'],
    ['LAST_YEAR', '2024-10-15'],
    ['NEXT_YEAR', '2026-10-15'],
    ['START_OF_WEEK', '2025-10-13'],
    ['END_OF_WEEK', '2025-10-19'],
    ['START_OF_MONTH', '2025-10-01'],
    ['END_OF_MONTH', '2025-10-31'],
    ['START_OF_YEAR', '2025-01-01'],
    ['END_OF_YEAR', '2025-12-31'],
    ['TODAY+30', '2025-11-14'],
    ['TODAY-15', '2025-09-30'],
  ])('%s → %s', (f, atteso) => expect(v(f)).toBe(atteso))

  it("valuta ogni funzione dell'elenco", () => {
    for (const [nome] of funzioniData)
      expect(v(nome), nome).toMatch(/^\d{4}-\d{2}-\d{2}$/)
  })

  it('la settimana va da lunedì a domenica, anche quando oggi è domenica o lunedì', () => {
    expect(v('START_OF_WEEK', new Date(2025, 9, 19))).toBe('2025-10-13') // domenica
    expect(v('END_OF_WEEK', new Date(2025, 9, 19))).toBe('2025-10-19')
    expect(v('START_OF_WEEK', new Date(2025, 9, 13))).toBe('2025-10-13') // lunedì
    expect(v('END_OF_WEEK', new Date(2025, 9, 13))).toBe('2025-10-19')
  })

  it('i mesi non sforano: 31 gennaio + 1 mese = fine febbraio', () => {
    expect(v('NEXT_MONTH', new Date(2025, 0, 31))).toBe('2025-02-28')
    expect(v('NEXT_MONTH', new Date(2024, 0, 31))).toBe('2024-02-29')
    expect(v('LAST_MONTH', new Date(2025, 2, 31))).toBe('2025-02-28')
    expect(v('NEXT_YEAR', new Date(2024, 1, 29))).toBe('2025-02-28')
  })

  it('attraversa i cambi di anno', () => {
    expect(v('TOMORROW', new Date(2025, 11, 31))).toBe('2026-01-01')
    expect(v('YESTERDAY', new Date(2026, 0, 1))).toBe('2025-12-31')
    expect(v('NEXT_MONTH', new Date(2025, 11, 15))).toBe('2026-01-15')
  })

  it("ignora l'ora: a mezzanotte e a fine giornata la data è la stessa", () => {
    expect(v('TODAY', new Date(2025, 9, 15, 0, 0, 0))).toBe('2025-10-15')
    expect(v('TODAY', new Date(2025, 9, 15, 23, 59, 59))).toBe('2025-10-15')
  })

  it('non valuta ciò che non è una funzione', () => {
    for (const x of [
      '',
      '2025-10-15',
      'OGGI',
      'TODAY+0',
      'TODAY+3651',
      'TODAY+',
      'TOMORROW+1',
    ])
      expect(v(x), x).toBeNull()
  })
})

describe('normalizzaFunzioneData', () => {
  it('porta in maiuscolo, toglie gli spazi e gli zeri iniziali', () => {
    expect(normalizzaFunzioneData(' next_week ')).toBe('NEXT_WEEK')
    expect(normalizzaFunzioneData('today - 7')).toBe('TODAY-7')
    expect(normalizzaFunzioneData('TODAY+007')).toBe('TODAY+7')
    expect(normalizzaFunzioneData(null)).toBeNull()
  })
})

describe('risolviDefault', () => {
  it('risolve le funzioni solo nei campi Data', () => {
    expect(risolviDefault('Data', 'TOMORROW', oggi)).toBe('2025-10-16')
    expect(risolviDefault('Data', '2024-01-02', oggi)).toBe('2024-01-02')
    expect(risolviDefault('Testo', 'TODAY', oggi)).toBe('TODAY')
  })
})

describe('etichettaFunzioneData', () => {
  it('descrive le funzioni in italiano', () => {
    expect(etichettaFunzioneData('TODAY')).toBe('Oggi')
    expect(etichettaFunzioneData('TODAY+30')).toBe('Oggi + 30 giorni')
    expect(etichettaFunzioneData('TODAY-7')).toBe('Oggi − 7 giorni')
    expect(etichettaFunzioneData('2025-10-15')).toBeNull()
  })
})

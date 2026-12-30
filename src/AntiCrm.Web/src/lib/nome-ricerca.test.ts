import { describe, expect, it } from 'vitest'
import {
  nomeCercabile,
  nomePrimaParola,
  nomeSenzaFormaGiuridica,
  urlCercaGoogleAzienda,
} from './nome-ricerca'

describe('nomePrimaParola', () => {
  it.each([
    ['ROSSI MARIO COSTRUZIONI S.R.L.', 'rossi'],
    ['Bianchi Impianti SRL', 'bianchi'],
    ['Verdi S.p.A.', 'verdi'],
    ['THINK ACADEMY S.R.L.S.', 'think'],
    ['Neri Società Cooperativa', 'neri'],
    ['SOCIETÀ AGRICOLA ROSSI SRL', 'agricola rossi'],
    ['Studio Rossi S.r.l.', 'studio rossi'],
    ['Azienda Agricola Verdi', 'azienda agricola verdi'],
    ['Kebula S.r.l.', 'kebula'],
    ['A.T.R. Servizi srl', 'atr'],
  ])('%s → %s', (ragione, atteso) => {
    expect(nomePrimaParola(ragione)).toBe(atteso)
  })

  it('vuoto o nullo → stringa vuota', () => {
    expect(nomePrimaParola(null)).toBe('')
    expect(nomePrimaParola('')).toBe('')
  })
})

describe('nomeCercabile', () => {
  it('toglie forma giuridica e società', () => {
    expect(nomeCercabile('Società Rossi S.R.L.S.')).toBe('rossi')
    expect(nomeCercabile('Rossi s.p.a.')).toBe('rossi')
  })
})

describe('nomeSenzaFormaGiuridica', () => {
  it.each([
    ['ROSSI MARIO COSTRUZIONI S.R.L.', 'ROSSI MARIO COSTRUZIONI'],
    ['Bianchi Impianti SRL', 'Bianchi Impianti'],
    ['Verdi S.p.A.', 'Verdi'],
    ['Neri & Figli S.n.c.', 'Neri & Figli'],
    ['Think Academy S.r.l.s.', 'Think Academy'],
    ['Rossi, S.r.l.', 'Rossi'],
    ['Bianchi S.r.l. unipersonale', 'Bianchi'],
    ['Società Agricola Rossi s.s.', 'Società Agricola Rossi'],
    ['Rossi Group S.p.A.', 'Rossi Group'],
    ['L’Orologeria Più S.a.s.', 'L’Orologeria Più'],
    ['AS Roma', 'AS Roma'],
    ['Kebula', 'Kebula'],
  ])('%s → %s', (ragione, atteso) => {
    expect(nomeSenzaFormaGiuridica(ragione)).toBe(atteso)
  })

  it('vuoto o nullo → stringa vuota', () => {
    expect(nomeSenzaFormaGiuridica(null)).toBe('')
    expect(nomeSenzaFormaGiuridica('  ')).toBe('')
  })
})

describe('urlCercaGoogleAzienda', () => {
  it('usa il nome intero senza forma giuridica e la città', () => {
    expect(
      urlCercaGoogleAzienda('ROSSI MARIO COSTRUZIONI S.R.L.', 'Torino')
    ).toBe(
      'https://www.google.com/search?q=ROSSI%20MARIO%20COSTRUZIONI%20Torino'
    )
  })
  it('senza città cerca solo il nome', () => {
    expect(urlCercaGoogleAzienda('Kebula S.r.l.')).toBe(
      'https://www.google.com/search?q=Kebula'
    )
  })
})

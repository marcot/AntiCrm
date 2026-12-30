import { describe, expect, it } from 'vitest'
import {
  componenteVuoto,
  MAX_PER_RIGA,
  MAX_RIGHE,
  type Componente,
} from './api'
import {
  aggiungi,
  contraiDaPienoRiga,
  espandiAPienoRiga,
  puoSpostare,
  rimuovi,
  sostituisci,
  sposta,
} from './layout'

const c = (titolo: string): Componente => ({ ...componenteVuoto(), titolo })
const titoli = (righe: Componente[][]) =>
  righe.map((r) => r.map((x) => x.titolo))

describe('layout dashboard', () => {
  it('aggiunge in coda alla riga fino a 3 componenti, poi rifiuta', () => {
    let righe = [[c('a')]]
    righe = aggiungi(righe, c('b'), 0)
    righe = aggiungi(righe, c('c'), 0)
    expect(titoli(righe)).toEqual([['a', 'b', 'c']])
    expect(righe[0].length).toBe(MAX_PER_RIGA)
    expect(titoli(aggiungi(righe, c('d'), 0))).toEqual([['a', 'b', 'c']])
  })

  it('senza riga crea una riga nuova in fondo, fino a 12 righe', () => {
    let righe: Componente[][] = []
    for (let i = 0; i < MAX_RIGHE + 2; i++) righe = aggiungi(righe, c(`r${i}`))
    expect(righe).toHaveLength(MAX_RIGHE)
  })

  it('rimuove un componente e scarta le righe rimaste vuote', () => {
    expect(titoli(rimuovi([[c('a')], [c('b'), c('c')]], 0, 0))).toEqual([
      ['b', 'c'],
    ])
    expect(titoli(rimuovi([[c('a'), c('b')]], 0, 0))).toEqual([['b']])
  })

  it('sostituisce un componente mantenendo la posizione', () => {
    expect(titoli(sostituisci([[c('a'), c('b')]], 0, 1, c('x')))).toEqual([
      ['a', 'x'],
    ])
  })

  it('sposta a sinistra e a destra nella riga', () => {
    const righe = [[c('a'), c('b'), c('c')]]
    expect(titoli(sposta(righe, 0, 2, 'sinistra'))).toEqual([['a', 'c', 'b']])
    expect(titoli(sposta(righe, 0, 0, 'destra'))).toEqual([['b', 'a', 'c']])
    expect(puoSpostare(righe, 0, 0, 'sinistra')).toBe(false)
    expect(puoSpostare(righe, 0, 2, 'destra')).toBe(false)
  })

  it('sposta su e giù verso la riga adiacente se c\u0027è posto', () => {
    const righe = [[c('a')], [c('b'), c('c')]]
    expect(titoli(sposta(righe, 1, 0, 'su'))).toEqual([['a', 'b'], ['c']])
    expect(titoli(sposta(righe, 0, 0, 'giu'))).toEqual([['b', 'c', 'a']])
  })

  it("scambia con l'ultimo della riga di destinazione se è piena", () => {
    const righe = [[c('a'), c('b'), c('c')], [c('d')]]
    // riga 0 è piena → 'd' va in riga 0, 'c' (ultimo) va in riga 1
    expect(puoSpostare(righe, 1, 0, 'su')).toBe(true)
    expect(titoli(sposta(righe, 1, 0, 'su'))).toEqual([
      ['a', 'b', 'd'],
      ['c'],
    ])
    // stesso scambio in direzione giù (serve riga sotto piena)
    const righeGiù = [[c('d')], [c('a'), c('b'), c('c')]]
    expect(puoSpostare(righeGiù, 0, 0, 'giu')).toBe(true)
    expect(titoli(sposta(righeGiù, 0, 0, 'giu'))).toEqual([
      ['c'],
      ['a', 'b', 'd'],
    ])
  })

  it('ai bordi crea una riga nuova anche per un singolo componente', () => {
    const due = [[c('a'), c('b')]]
    expect(titoli(sposta(due, 0, 0, 'su'))).toEqual([['a'], ['b']])
    expect(titoli(sposta(due, 0, 1, 'giu'))).toEqual([['a'], ['b']])
    const uno = [[c('a')]]
    // con MAX_RIGHE = 12, un singolo componente può salire/scendere
    expect(puoSpostare(uno, 0, 0, 'su')).toBe(true)
    expect(puoSpostare(uno, 0, 0, 'giu')).toBe(true)
    expect(titoli(sposta(uno, 0, 0, 'su'))).toEqual([['a']])
    expect(titoli(sposta(uno, 0, 0, 'giu'))).toEqual([['a']])
    // con più righe: il singolo componente si muove realmente
    const conRigaSotto = [[c('a')], [c('b')]]
    expect(titoli(sposta(conRigaSotto, 0, 0, 'su'))).toEqual([['a'], ['b']])
    // 'su' da riga 1 → va nella riga 0 (che ha posto)
    expect(titoli(sposta(conRigaSotto, 1, 0, 'su'))).toEqual([['a', 'b']])
    // 'giu' da riga 0 → va nella riga 1; riga 0 vuota viene rimossa
    expect(titoli(sposta(conRigaSotto, 0, 0, 'giu'))).toEqual([['b', 'a']])
  })

  describe('espandiAPienoRiga', () => {
    it('espande il primo di una riga e sposta gli altri in una nuova riga sotto', () => {
      const righe = [[c('a'), c('b'), c('c')]]
      // espando 'a' → riga: ['a' pieno], poi ['b', 'c']
      const risultato = espandiAPienoRiga(righe, 0, 0)
      expect(titoli(risultato)).toEqual([['a'], ['b', 'c']])
      expect(risultato[0][0].pienoRiga).toBe(true)
    })

    it('espande un componente di mezzo e sposta gli altri in ordine originale', () => {
      const righe = [[c('a'), c('b'), c('c')]]
      // espando 'b' → riga: ['b' pieno], poi gli altri in ordine originale
      const risultato = espandiAPienoRiga(righe, 0, 1)
      expect(titoli(risultato)).toEqual([['b'], ['a', 'c']])
    })

    it('i restanti oltre MAX_PER_RIGA vengono rimossi', () => {
      const righe = [[c('a'), c('b'), c('c'), c('d'), c('e')]]
      // espando 'a' → ['a' pieno], poi solo i primi 3 restanti
      const risultato = espandiAPienoRiga(righe, 0, 0)
      expect(titoli(risultato)).toEqual([['a'], ['b', 'c', 'd']])
      // 'e' viene rimosso (overflow)
    })

    it('le righe sopra e sotto restano invariate', () => {
      const righe = [
        [c('x'), c('y')],
        [c('a'), c('b'), c('c')],
        [c('d'), c('e'), c('f')],
      ]
      // riga 0 (x,y) → invariata
      // riga 1 (a,b,c) → espando 'a' → ['a' pieno], nuova riga ['b', 'c']
      // riga 2 originale (d,e,f) → invariata
      const risultato = espandiAPienoRiga(righe, 1, 0)
      expect(titoli(risultato)).toEqual([
        ['x', 'y'],
        ['a'],
        ['b', 'c'],
        ['d', 'e', 'f'],
      ])
    })

    it('out of bounds restituisce invariato', () => {
      const righe = [[c('a')]]
      expect(titoli(espandiAPienoRiga(righe, 5, 0))).toEqual([['a']])
      expect(titoli(espandiAPienoRiga(righe, 0, 5))).toEqual([['a']])
    })
  })

  describe('contraiDaPienoRiga', () => {
    it('rimuove il flag pienoRiga mantenendo la struttura delle righe', () => {
      const righe: Componente[][] = [[{ ...c('a'), pienoRiga: true }], [c('b')]]
      const risultato = contraiDaPienoRiga(righe, 0, 0)
      // La struttura viene mantenuta: 2 righe, il flag viene rimosso
      expect(risultato).toHaveLength(2)
      expect(risultato[0][0].pienoRiga).toBe(false)
      expect(risultato[1][0].titolo).toBe('b')
    })

    it('out of bounds restituisce invariato', () => {
      const righe = [[c('a')]]
      expect(contraiDaPienoRiga(righe, 5, 0)).toBe(righe)
    })
  })
})

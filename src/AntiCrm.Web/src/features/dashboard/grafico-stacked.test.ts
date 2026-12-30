import { describe, expect, it } from 'vitest'
import { indiceOrdinamento, type Risultato } from './api'
import { datiStacked } from './grafico-stacked'

/** Righe come le restituisce il server ordinando per provincia crescente (d0), poi per la misura. */
const r: Risultato = {
  dimensioniLabel: ['Provincia', 'Qualifica'],
  dimensioniTipo: ['Testo', 'Lista'],
  misureLabel: ['COUNT'],
  righe: [
    { d0: 'MI', d1: 'Nuova', m0: 1 },
    { d0: 'PA', d1: 'Contattata', m0: 2 },
    { d0: 'TO', d1: 'Nuova', m0: 5 },
    { d0: 'TO', d1: 'Contattata', m0: 1 },
  ],
}

describe('barre stacked e ordinamento del componente', () => {
  it('senza ordinamento le colonne vanno per totale decrescente', () => {
    expect(datiStacked(r, 0).punti.map((p) => p.nome)).toEqual([
      'TO',
      'PA',
      'MI',
    ])
  })

  it('ordinando per il primo raggruppamento le colonne seguono il server', () => {
    expect(datiStacked(r, 0, 0).punti.map((p) => p.nome)).toEqual([
      'MI',
      'PA',
      'TO',
    ])
  })

  it('ordinando per il secondo raggruppamento le serie seguono il server', () => {
    // Per totale «Nuova» (6) verrebbe prima comunque: si inverte l'ordine delle righe per distinguerlo.
    const inverso = { ...r, righe: [...r.righe].reverse() }
    expect(datiStacked(inverso, 0, 1).serie.map((s) => s.nome)).toEqual([
      'Contattata',
      'Nuova',
    ])
    expect(datiStacked(inverso, 0).serie.map((s) => s.nome)).toEqual([
      'Nuova',
      'Contattata',
    ])
  })

  it("l'indice dell'ordinamento è null se il campo non è tra i raggruppamenti", () => {
    const dimensioni = ['provincia', 'qualifica']
    expect(indiceOrdinamento({ dimensioni, ordinamento: null })).toBeNull()
    expect(
      indiceOrdinamento({
        dimensioni,
        ordinamento: { campo: 'qualifica', direzione: 'desc' },
      })
    ).toBe(1)
    expect(
      indiceOrdinamento({
        dimensioni,
        ordinamento: { campo: 'citta', direzione: 'asc' },
      })
    ).toBeNull()
  })
})

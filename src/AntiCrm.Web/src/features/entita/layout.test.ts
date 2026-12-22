import { describe, expect, it } from 'vitest'
import type { CampoDef, Sezione } from './campi-form'
import { disponiRelazioni, disponiSezioni, type LayoutUtente } from './layout'

const c = (key: string): CampoDef => ({
  key,
  label: key.toUpperCase(),
  tipo: 'Testo',
})

const sezioni: Sezione[] = [
  {
    titolo: 'Anagrafica',
    campi: [c('ragioneSociale'), c('telefono'), c('fatturato')],
  },
  { titolo: 'Note', campi: [c('note')] },
]

const senzaLayout: LayoutUtente = { sezioni: [], nascosti: [] }

describe('disponiSezioni', () => {
  it('senza layout le sezioni restano come sono (a due colonne di default)', () => {
    const r = disponiSezioni(sezioni, senzaLayout, 'Altri campi')
    expect(r.map((s) => s.titolo)).toEqual(['Anagrafica', 'Note'])
    expect(r[0].colonne).toBeUndefined()
    expect(r[0].campi.map((x) => x.key)).toEqual([
      'ragioneSociale',
      'telefono',
      'fatturato',
    ])
  })

  it('toglie i campi nascosti per il ruolo anche senza layout, e le sezioni che restano vuote', () => {
    const r = disponiSezioni(
      sezioni,
      { sezioni: [], nascosti: ['fatturato', 'note'] },
      'Altri campi'
    )
    expect(r).toHaveLength(1)
    expect(r[0].campi.map((x) => x.key)).toEqual(['ragioneSociale', 'telefono'])
  })

  it("segue l'ordine di sezioni e campi del layout, con le colonne salvate", () => {
    const layout: LayoutUtente = {
      sezioni: [
        { id: 'b', titolo: 'Contatti', colonne: 1, campi: ['telefono'] },
        {
          id: 'a',
          titolo: 'Dati',
          colonne: 2,
          campi: ['fatturato', 'ragioneSociale'],
        },
      ],
      nascosti: [],
    }
    const r = disponiSezioni(sezioni, layout, 'Altri campi')
    expect(r.map((s) => [s.titolo, s.colonne])).toEqual([
      ['Contatti', 1],
      ['Dati', 2],
      ['Altri campi', undefined],
    ])
    expect(r[1].campi.map((x) => x.key)).toEqual([
      'fatturato',
      'ragioneSociale',
    ])
  })

  it('un campo non nominato dal layout va in coda in «Altri campi», e nessun campo sparisce', () => {
    const layout: LayoutUtente = {
      sezioni: [
        { id: 'a', titolo: 'Dati', colonne: 2, campi: ['ragioneSociale'] },
      ],
      nascosti: [],
    }
    const r = disponiSezioni(sezioni, layout, 'Altri campi')
    const ultima = r[r.length - 1]
    expect(ultima.titolo).toBe('Altri campi')
    expect(ultima.campi.map((x) => x.key)).toEqual([
      'telefono',
      'fatturato',
      'note',
    ])
  })

  it('ignora le chiavi del layout che non esistono nel form e non duplica un campo', () => {
    const layout: LayoutUtente = {
      sezioni: [
        {
          id: 'a',
          titolo: 'Uno',
          colonne: 1,
          campi: ['telefono', 'inesistente'],
        },
        { id: 'b', titolo: 'Due', colonne: 1, campi: ['telefono', 'note'] },
      ],
      nascosti: [],
    }
    const r = disponiSezioni(sezioni, layout, 'Altri campi')
    expect(r.map((s) => s.campi.map((x) => x.key))).toEqual([
      ['telefono'],
      ['note'],
      ['ragioneSociale', 'fatturato'],
    ])
  })

  it('un campo nascosto non ricompare in «Altri campi» anche se il layout non lo nomina', () => {
    const layout: LayoutUtente = {
      sezioni: [
        { id: 'a', titolo: 'Dati', colonne: 2, campi: ['ragioneSociale'] },
      ],
      nascosti: ['telefono'],
    }
    const r = disponiSezioni(sezioni, layout, 'Altri campi')
    expect(r.flatMap((s) => s.campi.map((x) => x.key))).not.toContain(
      'telefono'
    )
  })
})

describe('disponiRelazioni', () => {
  const gruppi = [{ key: 'relazione-oggetto:1' }, { key: 'relazione-azienda:' }]

  it('usa il tab come default e sposta in scheda le relazioni configurate', () => {
    expect(
      disponiRelazioni(gruppi, {
        sezioni: [],
        nascosti: [],
        relazioni: [{ chiave: 'relazione-oggetto:1', presentazione: 'scheda' }],
      })
    ).toEqual({
      tab: [{ key: 'relazione-azienda:' }],
      scheda: [{ key: 'relazione-oggetto:1' }],
    })
  })
})

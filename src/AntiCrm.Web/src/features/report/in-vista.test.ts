import { describe, expect, it } from 'vitest'
import type { Spec } from './api'
import { reportConvertibile, reportInVista } from './in-vista'

const base: Spec = {
  radice: { tipo: 'azienda', oggettoId: null },
  join: [],
  colonne: [],
  filtri: [],
  ordinamento: [],
  raggruppamento: [],
  misure: [],
}

describe('reportInVista', () => {
  it('porta colonne, filtri e ordinamenti dell’oggetto principale e scarta quelli dei join', () => {
    const { query, scartati } = reportInVista({
      ...base,
      colonne: [
        { istanza: 'radice', campo: 'ragioneSociale' },
        { istanza: 'j1', campo: 'cognome' },
        { istanza: 'radice', campo: 'fatturato' },
      ],
      filtri: [
        { istanza: 'radice', campo: 'fatturato', op: 'gt', valore: '1000' },
        { istanza: 'radice', campo: 'sito', op: 'isEmpty', valore: '' },
        { istanza: 'j1', campo: 'email', op: 'contains', valore: 'x' },
      ],
      ordinamento: [
        { istanza: 'radice', campo: 'fatturato', desc: true },
        { istanza: 'j1', campo: 'cognome', desc: false },
      ],
    })
    expect(query.columns).toEqual(['ragioneSociale', 'fatturato'])
    expect(query.filters).toEqual([
      { field: 'fatturato', op: 'gt', value: '1000' },
      { field: 'sito', op: 'isEmpty' },
    ])
    expect(query.sort).toEqual([{ field: 'fatturato', desc: true }])
    expect(scartati.colonne).toBe(1)
    expect(scartati.filtri.map((f) => f.campo)).toEqual(['email'])
    expect(scartati.ordinamenti).toBe(1)
  })

  it('i report aggregati non sono convertibili', () => {
    expect(reportConvertibile(base)).toBe(true)
    expect(reportConvertibile({ ...base, misure: [{ funzione: 'count' }] })).toBe(false)
    expect(reportConvertibile({ ...base, raggruppamento: [{ istanza: 'radice', campo: 'citta' }] })).toBe(false)
  })

  it('i report con filtri uniti da O non sono convertibili: una vista li unisce solo in E', () => {
    const a = { istanza: 'radice', campo: 'citta', op: 'eq', valore: 'Roma' }
    const b = { istanza: 'radice', campo: 'citta', op: 'eq', valore: 'Milano' }
    expect(reportConvertibile({ ...base, filtri: [a, { ...b, logica: 'and' }] })).toBe(true)
    // Sul primo filtro la logica non conta.
    expect(reportConvertibile({ ...base, filtri: [{ ...a, logica: 'or' }, b] })).toBe(true)
    expect(reportConvertibile({ ...base, filtri: [a, { ...b, logica: 'or' }] })).toBe(false)
  })

  it('in un report di Contatti porta anche i filtri sull’Azienda collegata, se la vista li conosce', () => {
    const def: Spec = {
      ...base,
      radice: { tipo: 'contatto', oggettoId: null },
      join: [{ id: 'azienda', da: 'radice', relazioneId: null, core: 'azienda', inversa: false, opzionale: false }],
      colonne: [{ istanza: 'azienda', campo: 'ragioneSociale' }],
      filtri: [
        { istanza: 'radice', campo: 'ruolo', op: 'contains', valore: 'CEO' },
        { istanza: 'azienda', campo: 'fatturato', op: 'gt', valore: '1000000' },
        { istanza: 'azienda', campo: 'campoSconosciuto', op: 'eq', valore: 'x' },
      ],
      ordinamento: [{ istanza: 'azienda', campo: 'fatturato', desc: true }],
    }
    const { query, scartati } = reportInVista(def, new Set(['ruolo', 'azienda.ragioneSociale', 'azienda.fatturato']))
    expect(query.filters).toEqual([
      { field: 'ruolo', op: 'contains', value: 'CEO' },
      { field: 'azienda.fatturato', op: 'gt', value: '1000000' },
    ])
    expect(query.columns).toEqual(['azienda.ragioneSociale'])
    expect(query.sort).toEqual([{ field: 'azienda.fatturato', desc: true }])
    expect(scartati.filtri.map((f) => f.campo)).toEqual(['campoSconosciuto'])
  })
})

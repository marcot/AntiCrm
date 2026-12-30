import { describe, expect, it } from 'vitest'
import {
  toQuery,
  vistaEffettiva,
  VISTA_MODIFICATI_ID,
  VISTA_RECENTI_ID,
  VISTA_TUTTI_ID,
} from './query-state'

describe('stato delle viste di sistema', () => {
  it('usa i record visti di recente come vista iniziale', () => {
    expect(toQuery({}, ['titolo'])).toMatchObject({ sort: [], recenti: true })
    expect(toQuery({ v: VISTA_RECENTI_ID }, ['titolo'])).toMatchObject({
      sort: [],
      recenti: true,
    })
  })

  it('mantiene le viste Tutti e Modificati con i rispettivi ordinamenti', () => {
    expect(toQuery({ v: VISTA_TUTTI_ID }, ['titolo'])).toMatchObject({
      sort: [],
      recenti: false,
    })
    expect(toQuery({ v: VISTA_MODIFICATI_ID }, ['titolo'])).toMatchObject({
      sort: [{ field: 'updatedAt', desc: true }],
      recenti: false,
    })
  })

  it('non restringe ai record recenti una URL con filtri e senza vista esplicita', () => {
    const f = JSON.stringify([
      { field: 'createdAt', op: 'eq', value: 'THIS_MONTH' },
    ])
    expect(toQuery({ f }, ['name'])).toMatchObject({
      filters: [{ field: 'createdAt', op: 'eq', value: 'THIS_MONTH' }],
      recenti: false,
    })
    expect(toQuery({ v: VISTA_RECENTI_ID, f }, ['name']).recenti).toBe(true)
    expect(vistaEffettiva({ f })).toBe(VISTA_TUTTI_ID)
    expect(vistaEffettiva({ q: 'Email' })).toBe(VISTA_TUTTI_ID)
    expect(vistaEffettiva({})).toBe(VISTA_RECENTI_ID)
  })
})

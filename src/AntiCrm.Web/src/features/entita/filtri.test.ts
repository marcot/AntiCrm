import { describe, expect, it } from 'vitest'
import type { Colonna } from '@/lib/api'
import { defaultOp } from './filter-default'

describe('operatore iniziale dei filtri', () => {
  it('seleziona il periodo esatto per i campi data delle attività', () => {
    for (const tipo of ['Data', 'DataOra'] as const) {
      expect(defaultOp({ tipo } as Colonna)).toBe('eq')
    }
  })
})

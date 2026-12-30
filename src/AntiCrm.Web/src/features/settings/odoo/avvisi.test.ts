import { describe, expect, it } from 'vitest'
import type { MappaCampoOdoo } from '@/features/odoo/api'
import { avvisiMappature } from './avvisi'

const mappa = (
  entita: MappaCampoOdoo['entita'],
  destinazione: string
): MappaCampoOdoo => ({ entita, sorgente: 'telefono', destinazione })

describe('avvisi sulle mappature verso Odoo', () => {
  it('con la scrittura spenta non avvisa, anche senza mappature', () => {
    expect(avvisiMappature(false, [])).toEqual([])
  })

  it('con la scrittura accesa e nessuna mappatura avvisa per aziende e contatti', () => {
    const avvisi = avvisiMappature(true, [])
    expect(avvisi).toHaveLength(2)
    expect(avvisi[0]).toContain('le aziende')
    expect(avvisi[1]).toContain('i contatti')
  })

  it('senza la mappatura verso name avvisa che non si possono creare partner', () => {
    const avvisi = avvisiMappature(true, [
      mappa('azienda', 'phone'),
      mappa('contatto', 'name'),
    ])
    expect(avvisi).toEqual([
      'Per le aziende manca il campo scritto in «name»: si possono aggiornare i partner già in Odoo, ma non crearne di nuovi.',
    ])
  })

  it('con name mappato per entrambe le entità non avvisa', () => {
    expect(
      avvisiMappature(true, [
        mappa('azienda', 'name'),
        mappa('contatto', 'name'),
      ])
    ).toEqual([])
  })
})

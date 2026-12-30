import { describe, expect, it } from 'vitest'
import { haMisura, type Ordine } from './api'

describe('haMisura', () => {
  it('un ordinamento salvato su un campo ha misura null: non è una misura', () => {
    // Forma restituita dal server per i report salvati (es. report 28): `misura: null`.
    const salvato = {
      istanza: 'radice',
      campo: 'custom.1_sito',
      desc: false,
      misura: null,
    } satisfies Ordine
    expect(haMisura(salvato)).toBe(false)
  })

  it('misura assente o undefined non è una misura', () => {
    expect(
      haMisura({ istanza: 'radice', campo: 'ragioneSociale', desc: false })
    ).toBe(false)
    expect(haMisura({ misura: undefined, desc: true })).toBe(false)
  })

  it('l’indice 0 è una misura valida', () => {
    expect(haMisura({ misura: 0, desc: false })).toBe(true)
    expect(haMisura({ misura: 2, desc: true })).toBe(true)
  })
})

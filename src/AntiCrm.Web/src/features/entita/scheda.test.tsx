import { describe, expect, it } from 'vitest'
import { render } from 'vitest-browser-react'
import { Riepilogo } from './scheda'

describe('Riepilogo con colore di evidenza', () => {
  it('colora l’intero campo, etichetta e valore', async () => {
    const schermo = await render(
      <Riepilogo
        sezioni={[{ titolo: 'Anagrafica', campi: [{ key: 'stato', label: 'Stato', tipo: 'Testo', evidenza: 'red' }] }]}
        valori={{ stato: 'Urgente' }}
      />
    )

    const campo = schermo.getByText('Stato').element().parentElement
    expect(campo?.className).toContain('bg-red-100')
    expect(schermo.getByText('Urgente').element().parentElement).toBe(campo)
  })
})

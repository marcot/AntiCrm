import { describe, expect, it, vi } from 'vitest'
import { render } from 'vitest-browser-react'
import type { RisultatoOdoo } from './api'
import { BloccoOdooPersona } from './blocco-persona'

// Come per l'azienda: l'esito dell'hook si controlla dal test, senza chiamare Odoo né l'API.
const esito = vi.hoisted(() => ({ current: null as RisultatoOdoo | null }))

vi.mock('./api', () => ({
  useConfrontoOdoo: () => ({
    data: undefined,
    isPending: false,
    isFetching: false,
    error: null,
    refetch: () => {},
  }),
  useOdooPersona: () => ({
    data: esito.current,
    isPending: false,
    isFetching: false,
    refetch: () => {},
  }),
}))

describe('BloccoOdooPersona', () => {
  it('mostra i campi della persona e il link alla scheda in Odoo', async () => {
    esito.current = {
      stato: 'ok',
      messaggio: null,
      righe: [
        { etichetta: 'Nome', valore: 'Mario Rossi' },
        { etichetta: 'Azienda', valore: 'Acme Srl' },
      ],
      link: 'https://erp.test/web#id=55&model=res.partner&view_type=form',
      altri: 0,
    }

    const screen = await render(
      <BloccoOdooPersona id={3} email='mario@acme.it' />
    )

    await expect.element(screen.getByText('Mario Rossi')).toBeInTheDocument()
    await expect.element(screen.getByText('Acme Srl')).toBeInTheDocument()
    await expect
      .element(screen.getByRole('link', { name: /Apri in Odoo/ }))
      .toBeInTheDocument()
  })

  it("se l'email non corrisponde dice «non trovata» con l'email, non con la P.IVA", async () => {
    esito.current = {
      stato: 'nonTrovato',
      messaggio: null,
      righe: null,
      link: null,
      altri: 0,
    }

    const screen = await render(
      <BloccoOdooPersona id={3} email='mario@acme.it' />
    )

    await expect
      .element(screen.getByText('Non trovata in Odoo con questa email.'))
      .toBeInTheDocument()
  })

  it('senza email non compare, senza interrogare Odoo', async () => {
    esito.current = {
      stato: 'senzaEmail',
      messaggio: null,
      righe: null,
      link: null,
      altri: 0,
    }

    const screen = await render(<BloccoOdooPersona id={3} email={undefined} />)

    await expect
      .element(screen.getByText('Odoo', { exact: true }))
      .not.toBeInTheDocument()
  })
})

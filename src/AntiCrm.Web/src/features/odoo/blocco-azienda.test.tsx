import { describe, expect, it, vi } from 'vitest'
import { render } from 'vitest-browser-react'
import type { RisultatoOdoo } from './api'
import { BloccoOdoo } from './blocco-azienda'

// Il blocco legge il risultato dell'hook: lo si controlla dal test, senza chiamare Odoo né l'API.
const esito = vi.hoisted(() => ({ current: null as RisultatoOdoo | null }))

vi.mock('./api', () => ({
  useConfrontoOdoo: () => ({
    data: undefined,
    isPending: false,
    isFetching: false,
    error: null,
    refetch: () => {},
  }),
  useOdooAzienda: () => ({
    data: esito.current,
    isPending: false,
    isFetching: false,
    refetch: () => {},
  }),
}))

describe('BloccoOdoo', () => {
  it('mostra i campi del partner e il link alla scheda in Odoo, in una nuova finestra', async () => {
    esito.current = {
      stato: 'ok',
      messaggio: null,
      righe: [
        { etichetta: 'Nome', valore: 'Acme Srl' },
        { etichetta: 'Tipo account', valore: 'Cliente' },
      ],
      link: 'https://erp.test/web#id=42&model=res.partner&view_type=form',
      altri: 1,
    }

    const screen = await render(<BloccoOdoo id={7} partitaIva='07207120010' />)

    await expect.element(screen.getByText('Acme Srl')).toBeInTheDocument()
    await expect.element(screen.getByText('Cliente')).toBeInTheDocument()
    const link = screen.getByRole('link', { name: /Apri in Odoo/ })
    expect(link.element().getAttribute('href')).toBe(
      'https://erp.test/web#id=42&model=res.partner&view_type=form'
    )
    expect(link.element().getAttribute('target')).toBe('_blank')
    await expect.element(screen.getByText(/Altre 1 schede/)).toBeInTheDocument()
  })

  it("se non c'è corrispondenza mostra l'icona e il testo «non trovata»", async () => {
    esito.current = {
      stato: 'nonTrovato',
      messaggio: null,
      righe: null,
      link: null,
      altri: 0,
    }

    const screen = await render(<BloccoOdoo id={7} partitaIva='07207120010' />)

    await expect
      .element(screen.getByText(/Non trovata in Odoo/))
      .toBeInTheDocument()
  })

  it('con Odoo irraggiungibile offre di riprovare, senza rompere la scheda', async () => {
    esito.current = {
      stato: 'nonRaggiungibile',
      messaggio: null,
      righe: null,
      link: null,
      altri: 0,
    }

    const screen = await render(<BloccoOdoo id={7} partitaIva='07207120010' />)

    await expect
      .element(screen.getByText(/Odoo non risponde/))
      .toBeInTheDocument()
    await expect
      .element(screen.getByRole('button', { name: 'Riprova' }))
      .toBeInTheDocument()
  })

  it("non compare quando l'amministratore ha nascosto la sezione", async () => {
    esito.current = {
      stato: 'disattivato',
      messaggio: null,
      righe: null,
      link: null,
      altri: 0,
    }

    const screen = await render(<BloccoOdoo id={7} partitaIva='07207120010' />)

    await expect
      .element(screen.getByText('Odoo', { exact: true }))
      .not.toBeInTheDocument()
  })

  it("offre «Aggiorna in Odoo» se l'utente può scrivere da questa scheda", async () => {
    esito.current = {
      stato: 'ok',
      messaggio: null,
      righe: [{ etichetta: 'Nome', valore: 'Acme Srl' }],
      link: 'https://erp.test/web#id=42',
      altri: 0,
      scrivibile: true,
    }

    const screen = await render(<BloccoOdoo id={7} partitaIva='07207120010' />)

    await expect
      .element(screen.getByRole('button', { name: 'Aggiorna in Odoo' }))
      .toBeInTheDocument()
  })

  it("non offre la scrittura se l'utente non può scrivere", async () => {
    esito.current = {
      stato: 'ok',
      messaggio: null,
      righe: [{ etichetta: 'Nome', valore: 'Acme Srl' }],
      link: 'https://erp.test/web#id=42',
      altri: 0,
      scrivibile: false,
    }

    const screen = await render(<BloccoOdoo id={7} partitaIva='07207120010' />)

    await expect.element(screen.getByText('Acme Srl')).toBeInTheDocument()
    await expect
      .element(screen.getByRole('button', { name: 'Aggiorna in Odoo' }))
      .not.toBeInTheDocument()
  })

  it("non compare quando l'integrazione non è configurata", async () => {
    esito.current = {
      stato: 'nonConfigurato',
      messaggio: null,
      righe: null,
      link: null,
      altri: 0,
    }

    const screen = await render(<BloccoOdoo id={7} partitaIva='07207120010' />)

    await expect
      .element(screen.getByText('Odoo', { exact: true }))
      .not.toBeInTheDocument()
  })
})

import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { describe, expect, it, vi } from 'vitest'
import { render } from 'vitest-browser-react'
import type { ConfrontoOdoo } from './api'
import { ConfrontoOdooDialog } from './confronto-dialog'

// Il dialog legge il confronto dall'hook e scrive con api.post: entrambi si controllano dal test.
const stato = vi.hoisted(() => ({
  confronto: null as ConfrontoOdoo | null,
  inviato: null as unknown,
}))

vi.mock('./api', () => ({
  useConfrontoOdoo: () => ({
    data: stato.confronto,
    isPending: false,
    isFetching: false,
    error: null,
    refetch: () => {},
  }),
}))

vi.mock('@/lib/api', () => ({
  api: {
    post: async (_url: string, body: unknown) => {
      stato.inviato = body
      return {
        data: {
          creato: false,
          scritti: 0,
          contattoCreato: null,
          noteScritte: true,
          contattoAggiornato: 1,
        },
      }
    },
  },
  errorMessage: (e: unknown) => String(e),
}))

const confrontoAggiorna: ConfrontoOdoo = {
  modo: 'aggiorna',
  partnerId: 540,
  writeDate: '2026-10-13 10:00:00',
  righe: [
    {
      destinazione: 'phone',
      etichetta: 'Telefono',
      valoreAntiCrm: '02 111',
      valoreOdoo: '02 111',
      esito: 'uguale',
    },
  ],
  candidati: [],
  contattoPrincipale: {
    id: 9,
    nome: 'Giulia Verdi',
    email: 'giulia@esempio.it',
    telefono: null,
    ruolo: 'CTO',
  },
  contattoPrincipaleInOdoo: true,
  note: 'Note:\nCliente storico',
  noteInOdoo: false,
  contattoInOdoo: {
    partnerId: 541,
    writeDate: '2026-10-14 09:00:00',
    righe: [
      {
        destinazione: 'function',
        etichetta: 'Ruolo',
        valoreAntiCrm: 'CTO',
        valoreOdoo: null,
        esito: 'diverso',
      },
      {
        destinazione: 'phone',
        etichetta: 'Telefono',
        valoreAntiCrm: null,
        valoreOdoo: '333',
        esito: 'vuotoInAntiCrm',
      },
    ],
  },
}

function apri() {
  const qc = new QueryClient()
  return render(
    <QueryClientProvider client={qc}>
      <ConfrontoOdooDialog
        entita='azienda'
        id={7}
        aperto
        onOpenChange={() => {}}
      />
    </QueryClientProvider>
  )
}

describe('ConfrontoOdooDialog', () => {
  it('in aggiornamento propone le note e i campi del contatto principale già in Odoo', async () => {
    stato.confronto = confrontoAggiorna
    stato.inviato = null
    const screen = await apri()

    await expect
      .element(
        screen.getByRole('checkbox', {
          name: 'Aggiungi le note di AntiCRM al partner',
        })
      )
      .toBeChecked()
    await expect
      .element(screen.getByText(/Contatto principale in Odoo/))
      .toBeInTheDocument()
    await expect
      .element(
        screen.getByRole('checkbox', {
          name: 'Scrivi Ruolo nel contatto principale in Odoo',
        })
      )
      .toBeChecked()
    // Il telefono vuoto in AntiCRM cancellerebbe quello di Odoo: non è selezionato.
    await expect
      .element(
        screen.getByRole('checkbox', {
          name: 'Scrivi Telefono nel contatto principale in Odoo',
        })
      )
      .not.toBeChecked()

    await screen
      .getByRole('button', {
        name: 'Aggiorna 1 campo del contatto e aggiungi le note in Odoo',
      })
      .click()
    await vi.waitFor(() => expect(stato.inviato).not.toBeNull())
    expect(stato.inviato).toMatchObject({
      partnerId: 540,
      campi: [],
      scriviNote: true,
      creaContattoPrincipale: false,
      campiContatto: ['function'],
      contattoWriteDate: '2026-10-14 09:00:00',
    })
  })

  it('non ripropone le note già presenti nel partner', async () => {
    stato.confronto = {
      ...confrontoAggiorna,
      noteInOdoo: true,
      contattoInOdoo: null,
    }
    const screen = await apri()

    await expect
      .element(
        screen.getByText('Le note di AntiCRM sono già nel partner in Odoo.')
      )
      .toBeInTheDocument()
    await expect
      .element(
        screen.getByRole('checkbox', {
          name: 'Aggiungi le note di AntiCRM al partner',
        })
      )
      .not.toBeInTheDocument()
  })
})

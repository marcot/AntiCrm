import { AxiosError, AxiosHeaders } from 'axios'
import { describe, expect, it } from 'vitest'
import { render } from 'vitest-browser-react'
import { CampiForm } from './campi-form'

function erroreApi(
  data: {
    message: string
    errors?: Record<string, string[]>
    conflitti?: Record<
      string,
      { entita: string; id: number; etichetta: string }
    >
  },
  status = 400
) {
  const headers = new AxiosHeaders()
  return new AxiosError(
    data.message,
    'ERR_BAD_REQUEST',
    { headers },
    undefined,
    {
      data,
      status,
      statusText: status === 409 ? 'Conflict' : 'Bad Request',
      headers: {},
      config: { headers },
    }
  )
}

describe('CampiForm', () => {
  it('rende la chiave del record in conflitto come link alla scheda, in una nuova finestra', async () => {
    const screen = await render(
      <CampiForm
        sezioni={[
          {
            titolo: 'Anagrafica',
            campi: [{ key: 'partitaIva', label: 'Partita IVA', tipo: 'Testo' }],
          },
        ]}
        valori={{ partitaIva: '' }}
        submitLabel='Salva'
        onSubmit={() =>
          Promise.reject(
            erroreApi({
              message: 'Partita IVA già usata da A-000007',
              errors: {
                partitaIva: ['Partita IVA già usata da A-000007'],
              },
              conflitti: {
                partitaIva: {
                  entita: 'Azienda',
                  id: 7,
                  etichetta: 'A-000007',
                },
              },
            })
          )
        }
      />
    )

    await screen
      .getByRole('textbox', { name: 'Partita IVA' })
      .fill('07207120010')
    await screen.getByRole('button', { name: 'Salva' }).click()

    const link = screen.getByRole('link', { name: /A-000007/ })
    await expect.element(link).toBeVisible()
    await expect.element(link).toHaveAttribute('href', '/app/companies/7')
    await expect.element(link).toHaveAttribute('target', '_blank')
  })

  it('collega un valore unico di un oggetto custom alla sua scheda', async () => {
    const screen = await render(
      <CampiForm
        sezioni={[
          {
            titolo: 'Commessa',
            campi: [{ key: 'codice', label: 'Codice', tipo: 'Testo' }],
          },
        ]}
        valori={{ codice: '' }}
        submitLabel='Salva'
        onSubmit={() =>
          Promise.reject(
            erroreApi(
              {
                message: 'Codice «C-001» è già usato da «Prima»',
                errors: {
                  codice: ['Codice «C-001» è già usato da «Prima»'],
                },
                conflitti: {
                  codice: {
                    entita: 'commessa',
                    id: 42,
                    etichetta: 'Prima',
                  },
                },
              },
              409
            )
          )
        }
      />
    )

    await screen.getByRole('textbox', { name: 'Codice' }).fill('C-001')
    await screen.getByRole('button', { name: 'Salva' }).click()

    const link = screen.getByRole('link', { name: /Prima/ })
    await expect.element(link).toBeVisible()
    await expect
      .element(link)
      .toHaveAttribute('href', '/app/objects/commessa/42')
    await expect.element(link).toHaveAttribute('target', '_blank')
  })

  it('mostra nel form anche un conflitto DB non associabile a un campo visibile', async () => {
    const screen = await render(
      <CampiForm
        sezioni={[
          {
            titolo: 'Anagrafica',
            campi: [{ key: 'partitaIva', label: 'Partita IVA', tipo: 'Testo' }],
          },
        ]}
        valori={{ partitaIva: '' }}
        submitLabel='Salva'
        onSubmit={() =>
          Promise.reject(
            erroreApi(
              {
                message: 'Valore duplicato o in conflitto con un altro record',
              },
              409
            )
          )
        }
      />
    )

    await screen
      .getByRole('textbox', { name: 'Partita IVA' })
      .fill('07207120010')
    await screen.getByRole('button', { name: 'Salva' }).click()

    await expect
      .element(screen.getByRole('alert'))
      .toHaveTextContent('Valore duplicato o in conflitto con un altro record')
  })
})

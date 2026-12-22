import { describe, expect, it, vi } from 'vitest'
import { render } from 'vitest-browser-react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import type { Colonna } from '@/lib/api'
import { I18nProvider } from '@/i18n/provider'
import { Cella } from './cella'

const colonna = (evidenza?: string | null): Colonna => ({
  key: 'custom.scadenza',
  label: 'Scadenza',
  tipo: 'Testo',
  gruppo: 'Campi custom',
  defaultVisibile: true,
  opzioni: null,
  operatori: [],
  evidenza,
})

const nessunUtente = () => ''

describe('Cella con colore di evidenza', () => {
  it('evidenzia il valore con il colore del campo', async () => {
    const schermo = await render(
      <Cella col={colonna('red')} value='Urgente' nomeUtente={nessunUtente} />
    )
    const badge = schermo
      .getByText('Urgente')
      .element()
      .closest('span.inline-flex')
    expect(badge?.className).toContain('bg-red-300')
  })

  it('senza colore resta uno span semplice', async () => {
    const schermo = await render(
      <Cella col={colonna(null)} value='Urgente' nomeUtente={nessunUtente} />
    )
    const testo = schermo.getByText('Urgente').element()
    expect(testo.closest('span.inline-flex')).toBeNull()
  })

  it('con il colore legato a un valore evidenzia solo quel valore', async () => {
    const col = {
      ...colonna('red'),
      evidenzaSeValore: 'Email non corrispondente',
    }
    const rosso = await render(
      <Cella
        col={col}
        value='Email non corrispondente'
        nomeUtente={nessunUtente}
      />
    )
    expect(
      rosso
        .getByText('Email non corrispondente')
        .element()
        .closest('span.inline-flex')?.className
    ).toContain('bg-red-300')
    const neutro = await render(
      <Cella col={col} value='Sembra corrispondere' nomeUtente={nessunUtente} />
    )
    expect(
      neutro
        .getByText('Sembra corrispondere')
        .element()
        .closest('span.inline-flex')
    ).toBeNull()
  })

  it('un valore vuoto non viene evidenziato', async () => {
    const schermo = await render(
      <Cella col={colonna('red')} value={null} nomeUtente={nessunUtente} />
    )
    expect(
      schermo.getByLabelText('vuoto').element().closest('span.inline-flex')
    ).toBeNull()
  })
})

describe('Cella email', () => {
  const colonnaEmail = {
    ...colonna(),
    key: 'email',
    label: 'Email',
    tipo: 'Email' as const,
  }

  it('copia il valore della cella senza attivare il contenitore', async () => {
    const scrivi = vi
      .spyOn(navigator.clipboard, 'writeText')
      .mockResolvedValue()
    const contenitore = vi.fn()
    try {
      const schermo = await render(
        <QueryClientProvider client={new QueryClient()}>
          <I18nProvider>
            <div onClick={contenitore}>
              <Cella
                col={colonnaEmail}
                value='mario@example.it'
                nomeUtente={nessunUtente}
              />
            </div>
          </I18nProvider>
        </QueryClientProvider>
      )
      await schermo.getByRole('button', { name: 'Copia email' }).click()
      expect(scrivi).toHaveBeenCalledWith('mario@example.it')
      expect(contenitore).not.toHaveBeenCalled()
    } finally {
      scrivi.mockRestore()
    }
  })

  it('non mostra il pulsante quando l’indirizzo è vuoto', async () => {
    const schermo = await render(
      <Cella col={colonnaEmail} value={null} nomeUtente={nessunUtente} />
    )
    expect(
      schermo.getByRole('button', { name: 'Copia email' }).query()
    ).toBeNull()
  })
})

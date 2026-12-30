import { AxiosError, AxiosHeaders } from 'axios'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { render } from 'vitest-browser-react'
import { NuovoContattoDialog } from './nuovo'

const { apiPost, toastError, toastSuccess } = vi.hoisted(() => ({
  apiPost: vi.fn(),
  toastError: vi.fn(),
  toastSuccess: vi.fn(),
}))

vi.mock('@/lib/api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/lib/api')>()
  return {
    ...actual,
    api: { ...actual.api, post: apiPost },
    errorMessage: () => 'Errore di prova',
  }
})

vi.mock('sonner', () => ({
  toast: { error: toastError, success: toastSuccess },
}))

vi.mock('@/i18n/provider', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}))

vi.mock('@/features/entita/definizioni', () => ({
  useSezioniContatto: () => [
    {
      titolo: 'Contatto',
      campi: [
        { key: 'nome', label: 'Nome', tipo: 'Testo', obbligatorio: true },
      ],
    },
  ],
  useValoriPredefiniti: () => ({}),
}))

describe('NuovoContattoDialog', () => {
  beforeEach(() => {
    apiPost.mockReset()
    toastError.mockReset()
    toastSuccess.mockReset()
    apiPost.mockImplementation((url: string) =>
      url === '/aziende/query'
        ? Promise.resolve({
            data: {
              total: 1,
              columns: ['ragioneSociale', 'citta'],
              rows: [
                { id: 42, ragioneSociale: 'Azienda Esempio', citta: 'Roma' },
              ],
            },
          })
        : Promise.resolve({ data: { id: 11, crmKey: 'C-000011' } })
    )
  })

  it('seleziona un’Azienda visibile e crea il Contatto associato', async () => {
    const queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    })
    const screen = await render(
      <QueryClientProvider client={queryClient}>
        <NuovoContattoDialog open onOpenChange={vi.fn()} />
      </QueryClientProvider>
    )

    await screen.getByRole('combobox', { name: 'contacts.company' }).click()
    await screen
      .getByRole('combobox', { name: 'contacts.searchCompany' })
      .fill('Azienda')
    await expect
      .element(screen.getByRole('option', { name: /Azienda Esempio/ }))
      .toBeVisible()
    await screen.getByRole('option', { name: /Azienda Esempio/ }).click()
    await screen.getByRole('textbox', { name: 'Nome' }).fill('Ada')
    await screen.getByRole('button', { name: 'common.add' }).click()

    await expect
      .poll(() => apiPost.mock.calls.some(([url]) => url === '/contatti'))
      .toBe(true)
    expect(apiPost).toHaveBeenCalledWith('/contatti', {
      aziendaId: 42,
      campi: { nome: 'Ada' },
    })
  })

  it('non duplica nel toast un errore di validazione già mostrato sotto il campo', async () => {
    const scarta = (e: PromiseRejectionEvent) => e.preventDefault()
    window.addEventListener('unhandledrejection', scarta)
    const headers = new AxiosHeaders()
    apiPost.mockImplementation((url: string) => {
      if (url === '/aziende/query')
        return Promise.resolve({
          data: {
            total: 1,
            columns: ['ragioneSociale', 'citta'],
            rows: [
              { id: 42, ragioneSociale: 'Azienda Esempio', citta: 'Roma' },
            ],
          },
        })
      return Promise.reject(
        new AxiosError(
          'Nome già usato',
          'ERR_BAD_REQUEST',
          { headers },
          undefined,
          {
            data: {
              message: 'Nome già usato',
              errors: { nome: ['Nome già usato'] },
            },
            status: 400,
            statusText: 'Bad Request',
            headers: {},
            config: { headers },
          }
        )
      )
    })

    try {
      const queryClient = new QueryClient({
        defaultOptions: { queries: { retry: false } },
      })
      const screen = await render(
        <QueryClientProvider client={queryClient}>
          <NuovoContattoDialog open onOpenChange={vi.fn()} />
        </QueryClientProvider>
      )

      await screen.getByRole('combobox', { name: 'contacts.company' }).click()
      await screen
        .getByRole('combobox', { name: 'contacts.searchCompany' })
        .fill('Azienda')
      await expect
        .element(screen.getByRole('option', { name: /Azienda Esempio/ }))
        .toBeVisible()
      await screen.getByRole('option', { name: /Azienda Esempio/ }).click()
      await screen.getByRole('textbox', { name: 'Nome' }).fill('Ada')
      await screen.getByRole('button', { name: 'common.add' }).click()

      await expect.element(screen.getByText('Nome già usato')).toBeVisible()
      expect(toastError).not.toHaveBeenCalled()
    } finally {
      window.removeEventListener('unhandledrejection', scarta)
    }
  })
})

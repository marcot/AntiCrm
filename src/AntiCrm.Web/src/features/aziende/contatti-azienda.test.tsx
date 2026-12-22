import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { render } from 'vitest-browser-react'
import { ContattiAzienda } from './contatti-azienda'

const { apiPost, toastError, toastSuccess, clearSelection } = vi.hoisted(() => ({
  apiPost: vi.fn(),
  toastError: vi.fn(),
  toastSuccess: vi.fn(),
  clearSelection: vi.fn(),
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

vi.mock('@/features/arricchimento/azioni', () => ({
  AzioniArricchimento: () => null,
}))

vi.mock('@/components/confirm-dialog', () => ({
  ConfirmDialog: ({
    open,
    desc,
    handleConfirm,
  }: {
    open: boolean
    desc: string
    handleConfirm: () => void
  }) =>
    open ? (
      <div>
        <span>{desc}</span>
        <button onClick={handleConfirm}>confirm</button>
      </div>
    ) : null,
}))

vi.mock('@/features/entita/entity-list', () => ({
  EntityList: ({
    azioniMassa,
  }: {
    azioniMassa: (
      selection: { ids: number[] },
      total: number,
      clear: () => void
    ) => React.ReactNode
  }) => (
    <div>
      {azioniMassa({ ids: [10, 11] }, 2, clearSelection)}
    </div>
  ),
}))

describe('ContattiAzienda', () => {
  beforeEach(() => {
    apiPost.mockReset()
    toastError.mockReset()
    toastSuccess.mockReset()
    clearSelection.mockReset()
  })

  function renderComponent() {
    const queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    })
    return render(
      <QueryClientProvider client={queryClient}>
        <ContattiAzienda
          crmKey='A-000001'
          onNuovo={vi.fn()}
          onPrincipale={vi.fn()}
          onElimina={vi.fn()}
        />
      </QueryClientProvider>
    )
  }

  it('conferma e cancella la selezione dei contatti', async () => {
    apiPost.mockResolvedValue({ data: { eliminati: 2 } })
    const screen = await renderComponent()

    await screen
      .getByRole('button', { name: 'contacts.deleteSelected' })
      .click()
    await expect
      .element(screen.getByText('contacts.confirmDeleteMany'))
      .toBeVisible()
    await screen.getByRole('button', { name: 'confirm' }).click()

    await expect
      .poll(() => apiPost.mock.calls.length)
      .toBe(1)
    expect(apiPost).toHaveBeenCalledWith('/contatti/cancella-massa', {
      selezione: { ids: [10, 11], query: undefined },
    })
    expect(clearSelection).toHaveBeenCalledOnce()
    expect(toastSuccess).toHaveBeenCalledOnce()
  })

  it('mantiene la selezione se la cancellazione fallisce', async () => {
    apiPost.mockRejectedValue(new Error('fallimento'))
    const screen = await renderComponent()

    await screen
      .getByRole('button', { name: 'contacts.deleteSelected' })
      .click()
    await screen.getByRole('button', { name: 'confirm' }).click()

    await expect
      .poll(() => toastError.mock.calls.length)
      .toBe(1)
    expect(clearSelection).not.toHaveBeenCalled()
  })
})

import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { Button } from '@/components/ui/button'
import { ConfirmDialog } from '@/components/confirm-dialog'

/** Selezione di una vista: id espliciti oppure tutti i risultati della query. */
export type SelezioneDaEliminare = { ids: number[]; query?: unknown }

/**
 * Pulsante «Elimina selezionati» delle viste, con conferma. Il server applica le stesse regole della
 * cancellazione singola e rifiuta l'intera selezione se anche un solo record non si può eliminare.
 */
export function EliminaSelezione({
  url,
  selezione,
  n,
  onDone,
  invalida,
  conferma,
  esito,
}: {
  /** Endpoint POST di cancellazione massiva. */
  url: string
  selezione: SelezioneDaEliminare
  n: number
  onDone: () => void
  /** Prefissi delle query da ricaricare dopo l'eliminazione. */
  invalida: unknown[][]
  /** Testo di conferma, con il numero di record già formattato. */
  conferma: (count: string) => string
  /** Messaggio di esito, con il numero di record eliminati già formattato. */
  esito: (count: string) => string
}) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [aperto, setAperto] = useState(false)
  const elimina = useMutation({
    mutationFn: async () =>
      (
        await api.post<{ eliminati: number }>(url, {
          selezione: { ids: selezione.ids, query: selezione.query },
        })
      ).data,
    onSuccess: (r) => {
      toast.success(esito(formatNumero(r.eliminati)))
      for (const queryKey of invalida) qc.invalidateQueries({ queryKey })
      qc.invalidateQueries({ queryKey: ['storico'] })
      setAperto(false)
      onDone()
    },
    onError: (e) => {
      const msg = errorMessage(e)
      if (msg) toast.error(msg)
    },
  })

  return (
    <>
      <Button
        size='sm'
        variant='destructive'
        disabled={elimina.isPending || n === 0}
        onClick={() => setAperto(true)}
      >
        <Trash2 />
        {t('list.deleteSelected')}
      </Button>
      <ConfirmDialog
        open={aperto}
        onOpenChange={(v) => {
          if (!elimina.isPending) setAperto(v)
        }}
        title={t('list.deleteSelected')}
        desc={conferma(formatNumero(n))}
        confirmText={t('common.delete')}
        destructive
        isLoading={elimina.isPending}
        handleConfirm={() => elimina.mutate()}
      />
    </>
  )
}

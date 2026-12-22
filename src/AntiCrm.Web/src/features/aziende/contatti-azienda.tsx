import { useMemo, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { CheckCircle2, Plus, Star, Trash2 } from 'lucide-react'
import { cn } from '@/lib/utils'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { AzioniArricchimento } from '@/features/arricchimento/azioni'
import {
  EntityList,
  type Incorporata,
  type Selezione,
} from '@/features/entita/entity-list'
import type { ListSearch } from '@/features/entita/query-state'

const COLONNE = [
  'nomeCompleto',
  'ruolo',
  'email',
  'telefono',
  'esitoVerificaEmail',
  'statoImpiego',
]
// Servono alle azioni di riga, ai segni accanto al nome e al ruolo, ma non sono colonne da mostrare.
const SEMPRE = ['principale', 'attivo', 'ruoloCercato', 'prioritaRuolo']

/**
 * I Contatti di un'Azienda con la stessa lista della pagina Contatti (ricerca, filtri, ordinamenti, colonne,
 * paginazione, esportazione e azioni di massa), limitata all'Azienda con un filtro fisso sulla sua Chiave CRM.
 */
export function ContattiAzienda({
  crmKey,
  onNuovo,
  onPrincipale,
  onElimina,
}: {
  crmKey: string
  onNuovo: () => void
  onPrincipale: (id: number) => void
  onElimina: (c: { id: number; nome: string }) => void
}) {
  const qc = useQueryClient()
  const { t } = useI18n()
  const [search, setSearch] = useState<ListSearch>({})
  const [selezioneDaEliminare, setSelezioneDaEliminare] = useState<{
    selezione: Selezione
    totale: number
    pulisci: () => void
  } | null>(null)

  // `mutate` è stabile fra i render (il MutationObserver lo lega una volta sola): la memo di `incorporata`
  // può dipendere da lui e dal solo booleano di avanzamento, invece che dall'intero oggetto della mutation.
  const { mutate: identifica, isPending: identificando } = useMutation({
    mutationFn: async () => api.post('/aziende/contatti/identifica-principale', { crmKey }),
    onSuccess: () => {
      toast.success(t('companies.primaryIdentified'))
      qc.invalidateQueries({ queryKey: ['lista'] })
    },
    onError: (e) => {
      const msg = errorMessage(e)
      if (msg) toast.error(msg)
    },
  })

  const eliminaMassa = useMutation({
    mutationFn: async (selezione: Selezione) =>
      (
        await api.post<{ eliminati: number }>('/contatti/cancella-massa', {
          selezione: {
            ids: selezione.ids,
            query: selezione.query,
          },
        })
      ).data,
    onSuccess: (r) => {
      toast.success(
        t('contacts.deletedMany', { count: formatNumero(r.eliminati) })
      )
      qc.invalidateQueries({ queryKey: ['lista'] })
      qc.invalidateQueries({ queryKey: ['azienda'] })
      qc.invalidateQueries({ queryKey: ['storico'] })
    },
    onError: (e) => {
      const msg = errorMessage(e)
      if (msg) toast.error(msg)
    },
  })

  const incorporata = useMemo<Incorporata>(
    () => ({
      filtroFisso: [{ field: 'azienda.crmKey', op: 'eq', value: crmKey }],
      colonneDefault: COLONNE,
      colonneSempre: SEMPRE,
      // Il principale per primo, poi i Ruoli cercati per priorità (i senza categoria in fondo).
      ordinamentoDefault: [
        { field: 'principale', desc: true },
        { field: 'prioritaRuolo', desc: false },
      ],
      celle: {
        ruolo: (r) => (
          <>
            <span
              className={`block max-w-80 truncate ${r.ruoloCercato ? '' : 'text-muted-foreground'}`}
            >
              {r.ruolo ? String(r.ruolo) : '—'}
            </span>
            {r.ruoloCercato ? (
              <Badge
                variant='outline'
                className='mt-1 border-primary/40 text-primary'
                title={t('companies.roleCategoryTitle')}
              >
                {r.prioritaRuolo ? `${String(r.prioritaRuolo)} · ` : ''}
                {String(r.ruoloCercato)}
              </Badge>
            ) : null}
          </>
        ),
      },
      azioniIntestazione: ({ rows, totale }) => (
        <div className='flex gap-2'>
          {totale > 0 && !rows.some((r) => r.principale === true) && (
            <Button
              size='sm'
              variant='outline'
              disabled={identificando}
              onClick={() => identifica()}
            >
              <CheckCircle2 className='size-4' />
              {t('companies.identifyPrimary')}
            </Button>
          )}
          <Button size='sm' onClick={onNuovo}>
            <Plus />
            {t('common.addContact')}
          </Button>
        </div>
      ),
      decoraNome: (r) => (
        <>
          {r.principale ? (
            <Badge
              variant='outline'
              className='border-primary/40 bg-primary/10 text-primary'
            >
              <Star className='fill-current' aria-hidden />
              {t('common.primary')}
            </Badge>
          ) : null}
          {r.attivo === false ? (
            <Badge variant='outline'>{t('common.inactive')}</Badge>
          ) : null}
        </>
      ),
      classeRiga: (r) =>
        cn(
          r.principale === true && 'bg-primary/5 hover:bg-primary/10',
          r.attivo === false && 'text-muted-foreground'
        ),
      azioniRiga: (r) => {
        const nome = String(r.nomeCompleto ?? '')
        return (
          <>
            {!r.principale && (
              <Button
                variant='ghost'
                size='icon'
                className='text-muted-foreground'
                aria-label={`${t('common.makePrimary')}: ${nome}`}
                title={t('common.makePrimary')}
                onClick={() => onPrincipale(r.id)}
              >
                <Star />
              </Button>
            )}
            <Button
              variant='ghost'
              size='icon'
              className='text-muted-foreground hover:text-destructive'
              aria-label={`Elimina ${nome}`}
              onClick={() => onElimina({ id: r.id, nome })}
            >
              <Trash2 />
            </Button>
          </>
        )
      },
    }),
    [crmKey, onNuovo, onPrincipale, onElimina, identifica, identificando, t]
  )
  return (
    <>
      <EntityList
        entita='Contatto'
        titolo={t('common.contacts')}
        descrizione=''
        search={search}
        onSearch={setSearch}
        incorporata={incorporata}
        azioniMassa={(sel, n, pulisci) => (
          <>
            <Button
              size='sm'
              variant='destructive'
              disabled={eliminaMassa.isPending}
              onClick={() =>
                setSelezioneDaEliminare({ selezione: sel, totale: n, pulisci })
              }
            >
              <Trash2 />
              {t('contacts.deleteSelected')}
            </Button>
            <AzioniArricchimento entita='Contatto' selezione={sel} n={n} />
          </>
        )}
      />
    <ConfirmDialog
      open={selezioneDaEliminare !== null}
      onOpenChange={(aperto) => {
        if (!aperto && !eliminaMassa.isPending) setSelezioneDaEliminare(null)
      }}
      title={t('contacts.deleteSelected')}
      desc={t('contacts.confirmDeleteMany', {
        count: formatNumero(selezioneDaEliminare?.totale ?? 0),
      })}
      confirmText={t('common.delete')}
      destructive
      isLoading={eliminaMassa.isPending}
      handleConfirm={() => {
        const corrente = selezioneDaEliminare
        if (!corrente) return
        eliminaMassa.mutate(corrente.selezione, {
          onSuccess: () => {
            corrente.pulisci()
            setSelezioneDaEliminare(null)
          },
        })
      }}
    />
    </>
  )
}

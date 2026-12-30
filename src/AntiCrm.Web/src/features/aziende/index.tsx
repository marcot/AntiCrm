import { useMemo, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { ListChecks, Plus } from 'lucide-react'
import { toast } from 'sonner'
import { useMe } from '@/stores/auth-store'
import { api, type AziendaDettaglio } from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { AzioniArricchimento } from '@/features/arricchimento/azioni'
import { AggiornamentoMassivoDialog } from '@/features/entita/aggiornamento-massivo'
import { CampiForm } from '@/features/entita/campi-form'
import { useQualifiche } from '@/features/entita/catalogo'
import {
  useSezioniAzienda,
  useValoriPredefiniti,
} from '@/features/entita/definizioni'
import { EliminaSelezione } from '@/features/entita/elimina-selezione'
import { EntityList, type Selezione } from '@/features/entita/entity-list'
import { disponiSezioni, useLayoutUtente } from '@/features/entita/layout'
import { QualificaBadge } from '@/features/entita/qualifica-badge'
import type { ListSearch } from '@/features/entita/query-state'
import { BozzeOutlookDialog } from './bozze-outlook-dialog'

export function AziendeList({
  search,
  onSearch,
}: {
  search: ListSearch
  onSearch: (s: ListSearch) => void
}) {
  const [nuova, setNuova] = useState(false)
  const { t } = useI18n()
  const me = useMe()
  return (
    <>
      <EntityList
        entita='Azienda'
        titolo={t('nav.companies')}
        descrizione={t('companies.description')}
        search={search}
        onSearch={onSearch}
        azioniTitolo={
          <Button onClick={() => setNuova(true)}>
            <Plus />
            {t('companies.new')}
          </Button>
        }
        azioniMassa={(sel, n, pulisci) => (
          <>
            <CambiaQualifica selezione={sel} n={n} onDone={pulisci} />
            <AggiornamentoMassivoDialog
              entita='Azienda'
              selezione={sel}
              n={n}
            />
            <AzioniArricchimento entita='Azienda' selezione={sel} n={n} />
            <BozzeOutlookDialog selezione={sel} n={n} onDone={pulisci} />
            <BozzeOutlookDialog selezione={sel} n={n} onDone={pulisci} invio />
            {/* Come la cancellazione singola, quella massiva delle aziende è riservata agli Admin. */}
            {me?.isAdmin && (
              <EliminaSelezione
                url='/aziende/cancella-massa'
                selezione={sel}
                n={n}
                onDone={pulisci}
                invalida={[['lista'], ['azienda']]}
                conferma={(count) =>
                  t('companies.confirmDeleteMany', { count })
                }
                esito={(count) => t('companies.deletedMany', { count })}
              />
            )}
          </>
        )}
      />
      <NuovaAzienda open={nuova} onOpenChange={setNuova} />
    </>
  )
}

function CambiaQualifica({
  selezione,
  n,
  onDone,
}: {
  selezione: Selezione
  n: number
  onDone: () => void
}) {
  const { t } = useI18n()
  const { data: qualifiche = [] } = useQualifiche()
  const qc = useQueryClient()
  const [scelta, setScelta] = useState<string | null>(null)
  const m = useMutation({
    mutationFn: async (qualifica: string) =>
      (
        await api.post<{ modificate: number }>('/aziende/bulk-qualifica', {
          selezione: { ids: selezione.ids, query: selezione.query },
          qualifica,
        })
      ).data,
    onSuccess: (r, q) => {
      toast.success(
        t('companies.bulkQualificationDone', {
          count: formatNumero(r.modificate),
          qualification: q,
        })
      )
      qc.invalidateQueries({ queryKey: ['lista'] })
      onDone()
    },
  })
  return (
    <>
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button size='sm' variant='outline'>
            <ListChecks />
            {t('companies.changeQualification')}
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align='end'>
          <DropdownMenuLabel>
            {t('companies.newQualification')}
          </DropdownMenuLabel>
          {qualifiche
            .filter((q) => q.attiva)
            .map((q) => (
              <DropdownMenuItem key={q.id} onClick={() => setScelta(q.nome)}>
                <QualificaBadge nome={q.nome} />
              </DropdownMenuItem>
            ))}
        </DropdownMenuContent>
      </DropdownMenu>
      <ConfirmDialog
        open={scelta !== null}
        onOpenChange={(o) => !o && setScelta(null)}
        title={t('companies.changeQualification')}
        desc={t('companies.confirmQualification', {
          qualification: scelta ?? '',
          count: formatNumero(n),
        })}
        confirmText={t('common.confirm')}
        isLoading={m.isPending}
        handleConfirm={() => {
          if (scelta) m.mutate(scelta)
          setScelta(null)
        }}
      />
    </>
  )
}

function NuovaAzienda({
  open,
  onOpenChange,
}: {
  open: boolean
  onOpenChange: (o: boolean) => void
}) {
  const { t } = useI18n()
  const sezioni = useSezioniAzienda()
  // Stesso ordine della scheda: prima il layout dell'Admin, poi le due prime sezioni della creazione rapida.
  const { data: layoutAzienda } = useLayoutUtente('azienda')
  const sezioniDisposte = useMemo(
    () =>
      sezioni &&
      disponiSezioni(
        sezioni,
        layoutAzienda,
        t('objectManager.layoutAltriCampi')
      ),
    [sezioni, layoutAzienda, t]
  )
  const defaults = useValoriPredefiniti('Azienda')
  const navigate = useNavigate()
  const qc = useQueryClient()
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className='max-h-[90svh] overflow-y-auto sm:max-w-2xl'>
        <DialogHeader>
          <DialogTitle>{t('companies.new')}</DialogTitle>
          <DialogDescription>{t('companies.newDescription')}</DialogDescription>
        </DialogHeader>
        {sezioniDisposte && (
          <CampiForm
            idPrefix='nuova-azienda'
            sezioni={sezioniDisposte.slice(0, 2)}
            valori={defaults ?? {}}
            submitLabel={t('companies.create')}
            onCancel={() => onOpenChange(false)}
            onSubmit={async (campi) => {
              const { data } = await api.post<AziendaDettaglio>('/aziende', {
                campi: { qualifica: 'Da valutare', ...campi },
              })
              toast.success(t('companies.created', { key: data.crmKey }))
              qc.invalidateQueries({ queryKey: ['lista'] })
              onOpenChange(false)
              navigate({
                to: '/companies/$id',
                params: { id: String(data.id) },
              })
            }}
          />
        )}
      </DialogContent>
    </Dialog>
  )
}

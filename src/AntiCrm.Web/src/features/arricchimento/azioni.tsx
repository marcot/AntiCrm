import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Check, Layers, Sparkles, X } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage, type Entita } from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { ActionTooltip } from '@/components/action-tooltip'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { TestoConLink } from '@/components/testo-con-link'
import type { Selezione } from '@/features/entita/entity-list'
import {
  etichettaCampo,
  formatDurata,
  useTipi,
  valoreLeggibile,
  type Job,
  type Proposta,
  type TipoArricchimento,
} from './api'
import { ValoreProposto } from './valore-proposto'

const TUTTI = 'tutti'

/**
 * Menu "Arricchisci": lancia un'operazione (o tutte) sul record o sulla selezione. Non blocca: le operazioni
 * girano in background e se ne possono lanciare altre subito. L'avanzamento sulla scheda lo mostra ArricchimentiInCorso.
 */
export function AzioniArricchimento({
  entita,
  selezione,
  n,
  singolo,
}: {
  entita: Entita
  selezione: Selezione
  n: number
  singolo?: boolean
}) {
  const qc = useQueryClient()
  const { t: translate } = useI18n()
  const { data: tipi = [] } = useTipi()
  const [scelto, setScelto] = useState<TipoArricchimento | typeof TUTTI | null>(
    null
  )
  const disponibili = tipi.filter((t) => t.entita === entita && !t.soloDialog)
  const attivi = disponibili.filter((t) => !t.nonDisponibile)

  const dopo = () => {
    qc.invalidateQueries({ queryKey: ['jobs'] })
  }
  const avvia = useMutation({
    mutationFn: async (t: TipoArricchimento) =>
      (
        await api.post<{ job: Job; stimaSecondi: number }>('/jobs', {
          tipo: t.tipo,
          selezione: { ids: selezione.ids, query: selezione.query },
        })
      ).data,
    onSuccess: (r) => {
      dopo()
      if (singolo)
        toast.info(
          translate('enrichment.startedOne', {
            description: r.job.descrizione ?? '',
          })
        )
      else
        toast.success(
          <span>
            {translate('enrichment.queuedLink', {
              description: r.job.descrizione ?? '',
            })}{' '}
            <Link
              to='/jobs/$id'
              params={{ id: String(r.job.id) }}
              className='underline'
            >
              {translate('enrichment.followProgress')}
            </Link>
          </span>
        )
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const avviaTutti = useMutation({
    mutationFn: async () =>
      (
        await api.post<{
          jobs: Job[]
          nonDisponibili: { tipo: string; nome: string; motivo: string }[]
        }>('/jobs/tutti', {
          entita,
          selezione: { ids: selezione.ids, query: selezione.query },
        })
      ).data,
    onSuccess: (r) => {
      dopo()
      toast.success(
        <span>
          {translate('enrichment.startedMany', { count: r.jobs.length })}
          {r.nonDisponibili.length
            ? ` ${translate('enrichment.unavailableCount', { count: r.nonDisponibili.length })}`
            : ''}
          .{' '}
          {!singolo && (
            <Link to='/jobs' className='underline'>
              {translate('enrichment.followProgress')}
            </Link>
          )}
        </span>
      )
      if (r.nonDisponibili.length)
        toast.warning(
          translate('enrichment.unavailable', {
            items: r.nonDisponibili
              .map((x) => `${x.nome} (${x.motivo})`)
              .join('; '),
          })
        )
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  if (disponibili.length === 0) return null
  const lancia = (x: TipoArricchimento | typeof TUTTI) => {
    if (singolo) {
      if (x === TUTTI) avviaTutti.mutate()
      else avvia.mutate(x)
    } else setScelto(x)
  }
  const stimaTutti = attivi.reduce((acc, t) => acc + t.secondiStimati, 0)

  return (
    <>
      <DropdownMenu>
        <ActionTooltip label={translate('enrichment.enrich')}>
          <DropdownMenuTrigger asChild>
            <Button
              variant='outline'
              size='icon'
              aria-label={translate('enrichment.enrich')}
            >
              <Sparkles />
            </Button>
          </DropdownMenuTrigger>
        </ActionTooltip>
        <DropdownMenuContent align='end' className='w-80'>
          <DropdownMenuLabel>
            {singolo
              ? translate('enrichment.andChecks')
              : translate('enrichment.onRecords', { count: formatNumero(n) })}
          </DropdownMenuLabel>
          <DropdownMenuItem
            disabled={attivi.length === 0}
            onClick={() => lancia(TUTTI)}
            className='flex-col items-start gap-0.5'
          >
            <span className='flex items-center gap-2 font-medium'>
              <Layers className='size-4' />
              {translate('enrichment.allAvailable')}
            </span>
            <span className='text-xs text-muted-foreground'>
              {translate('enrichment.operationsOrder', {
                count: attivi.length,
              })}
            </span>
          </DropdownMenuItem>
          <DropdownMenuSeparator />
          {disponibili.map((t) => (
            <DropdownMenuItem
              key={t.tipo}
              disabled={!!t.nonDisponibile}
              onClick={() => lancia(t)}
              className='flex-col items-start gap-0.5'
            >
              <span className='font-medium'>{t.nome}</span>
              <span className='text-xs text-muted-foreground'>
                {t.nonDisponibile ?? t.descrizione}
              </span>
            </DropdownMenuItem>
          ))}
        </DropdownMenuContent>
      </DropdownMenu>
      <ConfirmDialog
        open={scelto !== null}
        onOpenChange={(o) => !o && setScelto(null)}
        title={
          scelto === TUTTI
            ? translate('enrichment.allAvailable')
            : (scelto?.nome ?? '')
        }
        desc={
          scelto === TUTTI
            ? translate('enrichment.confirmAll', {
                count: formatNumero(n),
                types: attivi.map((t) => t.nome).join(', '),
                duration: formatDurata(n * stimaTutti),
              })
            : scelto
              ? translate('enrichment.confirmOne', {
                  description: scelto.descrizione ?? '',
                  count: formatNumero(n),
                  duration: formatDurata(n * scelto.secondiStimati),
                })
              : ''
        }
        confirmText={translate('enrichment.start')}
        handleConfirm={() => {
          if (scelto === TUTTI) avviaTutti.mutate()
          else if (scelto) avvia.mutate(scelto)
          setScelto(null)
        }}
      />
    </>
  )
}

/** Proposte in attesa per un record, con accetta/rifiuta. */
export function ProposteRiquadro({
  entita,
  id,
}: {
  entita: Entita
  id: number
}) {
  const qc = useQueryClient()
  const { t } = useI18n()
  const { data: tipi } = useTipi()
  const { data } = useQuery({
    queryKey: ['proposte', entita, id],
    queryFn: async () =>
      (
        await api.get<{ total: number; rows: Proposta[] }>('/proposte', {
          params: { entita, entitaId: id },
        })
      ).data,
  })
  const decidi = useMutation({
    mutationFn: async ({
      ids,
      azione,
    }: {
      ids: number[]
      azione: 'applica' | 'rifiuta'
    }) =>
      (
        await api.post<{ ok: number; errori: string[] }>('/proposte/decidi', {
          ids,
          azione,
        })
      ).data,
    onSuccess: (r, v) => {
      if (r.errori.length) toast.error(r.errori.join('\n'))
      else
        toast.success(
          v.azione === 'applica'
            ? t('suggestions.appliedOne')
            : t('suggestions.rejectedOne')
        )
      qc.invalidateQueries({ queryKey: ['proposte'] })
      qc.invalidateQueries({
        queryKey: [entita === 'Azienda' ? 'azienda' : 'contatto', id],
      })
      qc.invalidateQueries({ queryKey: ['storico'] })
    },
  })
  const rows = data?.rows ?? []
  if (rows.length === 0) return null
  return (
    <Alert>
      <Sparkles />
      <AlertTitle>
        {rows.length === 1
          ? t('suggestions.oneToReview')
          : t('suggestions.manyToReview', { count: rows.length })}
      </AlertTitle>
      <AlertDescription>
        <ul className='mt-2 grid w-full gap-3'>
          {rows.map((p) => (
            <li
              key={p.id}
              className='grid gap-1 rounded-md border bg-background p-3 text-foreground'
            >
              <div className='flex flex-wrap items-center gap-2'>
                <Badge variant='secondary'>
                  {etichettaCampo[p.campo] ?? p.campo}
                </Badge>
                <span className='text-xs text-muted-foreground'>
                  {tipi?.find((t) => t.tipo === p.tipo)?.nome ?? p.tipo} ·{' '}
                  {t('suggestions.confidenceValue', { value: p.confidenza })}
                </span>
                <div className='ms-auto flex gap-1'>
                  <Button
                    type='button'
                    size='icon'
                    variant='ghost'
                    aria-label={t('suggestions.apply')}
                    title={t('suggestions.apply')}
                    onClick={() =>
                      decidi.mutate({ ids: [p.id], azione: 'applica' })
                    }
                    disabled={decidi.isPending}
                  >
                    <Check />
                  </Button>
                  <Button
                    type='button'
                    size='icon'
                    variant='ghost'
                    aria-label={t('suggestions.reject')}
                    title={t('suggestions.reject')}
                    onClick={() =>
                      decidi.mutate({ ids: [p.id], azione: 'rifiuta' })
                    }
                    disabled={decidi.isPending}
                  >
                    <X />
                  </Button>
                </div>
              </div>
              <p className='text-sm'>
                {p.valoreAttuale && p.campo !== 'nuovo-contatto' && (
                  <>
                    <del className='text-muted-foreground'>
                      <TestoConLink
                        testo={valoreLeggibile(p.campo, p.valoreAttuale)}
                      />
                    </del>{' '}
                    →{' '}
                  </>
                )}
                <strong>
                  <ValoreProposto campo={p.campo} valore={p.valoreProposto} />
                </strong>
              </p>
              {p.evidenze && (
                <p className='text-xs text-muted-foreground'>
                  <TestoConLink testo={p.evidenze} />
                </p>
              )}
            </li>
          ))}
        </ul>
      </AlertDescription>
    </Alert>
  )
}

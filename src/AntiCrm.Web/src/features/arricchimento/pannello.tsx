import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  AlertTriangle,
  Ban,
  CheckCircle2,
  Clock,
  Info,
  Loader2,
  PauseCircle,
  X,
  XCircle,
} from 'lucide-react'
import { toast } from 'sonner'
import { api, type Entita } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from '@/components/ui/popover'
import { TestoConLink } from '@/components/testo-con-link'
import {
  nomeTipo,
  useEventiJob,
  useTipi,
  type Livello,
  type OperazioneRecord,
} from './api'

const attiva = (o: OperazioneRecord) =>
  o.statoItem === 'InCoda' || o.statoItem === 'InCorso'

function Icona({ o }: { o: OperazioneRecord }) {
  const { t } = useI18n()
  if (o.job.stato === 'InPausa' && attiva(o))
    return (
      <PauseCircle
        className='size-4 text-amber-600'
        aria-label={t('enrichment.paused')}
      />
    )
  if (o.statoItem === 'InCorso')
    return (
      <Loader2
        className='size-4 animate-spin text-primary'
        aria-label={t('enrichment.inProgress')}
      />
    )
  if (o.statoItem === 'InCoda')
    return (
      <Clock
        className='size-4 text-muted-foreground'
        aria-label={t('enrichment.queued')}
      />
    )
  if (o.livello === 'errore' || o.statoItem === 'Fallito')
    return (
      <XCircle
        className='size-4 text-destructive'
        aria-label={t('enrichment.error')}
      />
    )
  if (o.livello === 'avviso')
    return (
      <AlertTriangle
        className='size-4 text-amber-600'
        aria-label={t('enrichment.warning')}
      />
    )
  if (o.statoItem === 'Saltato')
    return (
      <Info
        className='size-4 text-muted-foreground'
        aria-label={t('enrichment.skipped')}
      />
    )
  if (o.statoItem === 'Annullato')
    return (
      <Ban
        className='size-4 text-muted-foreground'
        aria-label={t('enrichment.cancelled')}
      />
    )
  return (
    <CheckCircle2
      className='size-4 text-green-700 dark:text-green-500'
      aria-label={t('enrichment.completed')}
    />
  )
}

function Stato({
  o,
  tutte,
}: {
  o: OperazioneRecord
  tutte: OperazioneRecord[]
}) {
  const { t } = useI18n()
  const { data: tipi } = useTipi()
  if (o.job.stato === 'InPausa' && attiva(o))
    return (
      <>
        {t('enrichment.paused')}: {o.job.motivoPausa}
      </>
    )
  if (o.statoItem === 'InCoda') {
    const prima = o.job.dopoJobId
      ? tutte.find((x) => x.job.id === o.job.dopoJobId)
      : undefined
    if (prima && attiva(prima))
      return (
        <>
          {t('enrichment.waitingFor', { type: nomeTipo(tipi, prima.job.tipo) })}
        </>
      )
    if (o.prossimoTentativo)
      return (
        <>
          {t('enrichment.retryAt', {
            time:
              formatDataOra(o.prossimoTentativo).split(', ')[1] ??
              formatDataOra(o.prossimoTentativo),
            error: o.errore ?? '',
          })}
        </>
      )
    return <>{t('enrichment.queued')}</>
  }
  if (o.statoItem === 'InCorso') return <>{t('enrichment.statusInProgress')}</>
  const testo = o.riepilogo ?? o.errore ?? o.statoItem
  return (
    <TestoConLink
      testo={o.esitoEtichetta ? `${o.esitoEtichetta}: ${testo}` : testo}
    />
  )
}

/**
 * Operazioni di arricchimento del record: in coda, in corso e concluse da poco. Aggiornate in tempo reale; a fine
 * operazione un avviso (verde, giallo per un'anomalia, rosso per un errore). L'esito resta nello storico del record.
 */
export function ArricchimentiInCorso({
  entita,
  id,
}: {
  entita: Entita
  id: number
}) {
  const qc = useQueryClient()
  const { t } = useI18n()
  const { data: tipi } = useTipi()
  const [nascosti, setNascosti] = useState<Set<number>>(new Set())
  const chiave = ['jobs', 'record', entita, id]
  const { data = [] } = useQuery({
    queryKey: chiave,
    queryFn: async () =>
      (
        await api.get<OperazioneRecord[]>('/jobs/record', {
          params: { entita, id },
        })
      ).data,
    refetchInterval: (q) => (q.state.data?.some(attiva) ? 5000 : false),
  })

  useEventiJob(0, (e) => {
    if (e.entita !== entita || e.entitaId !== id) {
      // Un job in pausa o ripreso riguarda anche le operazioni in coda di questo record.
      if (!e.entitaId) qc.invalidateQueries({ queryKey: chiave })
      return
    }
    qc.invalidateQueries({ queryKey: chiave })
    qc.invalidateQueries({
      queryKey: [entita === 'Azienda' ? 'azienda' : 'contatto', id],
    })
    qc.invalidateQueries({ queryKey: ['proposte'] })
    qc.invalidateQueries({ queryKey: ['storico'] })
    const titolo = nomeTipo(tipi, e.tipo ?? '')
    const testo = e.messaggio ?? ''
    const opzioni = {
      description: testo,
      duration: e.livello === 'info' ? 5000 : 12000,
    }
    const livello: Livello = e.livello ?? 'info'
    if (livello === 'errore') toast.error(titolo, opzioni)
    else if (livello === 'avviso') toast.warning(titolo, opzioni)
    else toast.success(titolo, opzioni)
  })

  const visibili = data.filter((o) => !nascosti.has(o.itemId))
  if (visibili.length === 0) return null
  const concluse = visibili.filter((o) => !attiva(o))
  const inCorso = visibili.length - concluse.length

  // Una sola riga: un chip per operazione (icona + nome); il dettaglio si apre cliccando il chip.
  return (
    <section
      aria-labelledby='arr-titolo'
      className='flex min-w-0 items-center gap-2 text-sm'
    >
      <h2 id='arr-titolo' className='shrink-0 font-medium'>
        {t('enrichment.title')}
        {inCorso > 0 ? ` · ${t('enrichment.running', { count: inCorso })}` : ''}
      </h2>
      <ul
        className='flex min-w-0 flex-1 items-center gap-1.5 overflow-x-auto py-0.5'
        aria-live='polite'
      >
        {visibili.map((o) => (
          <li key={o.itemId} className='shrink-0'>
            <Popover>
              <PopoverTrigger
                className={cn(
                  'inline-flex h-7 items-center gap-1.5 rounded-full border px-2.5 text-xs hover:bg-accent focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none',
                  o.livello === 'avviso' &&
                    !attiva(o) &&
                    'border-amber-400 bg-amber-50 dark:border-amber-700 dark:bg-amber-950/40',
                  (o.livello === 'errore' || o.statoItem === 'Fallito') &&
                    'border-red-400 bg-red-50 dark:border-red-700 dark:bg-red-950/40'
                )}
              >
                <Icona o={o} />
                {nomeTipo(tipi, o.job.tipo)}
              </PopoverTrigger>
              <PopoverContent className='grid w-80 gap-2 text-sm'>
                <p className='font-medium'>{nomeTipo(tipi, o.job.tipo)}</p>
                <p className='break-words text-muted-foreground'>
                  <Stato o={o} tutte={data} />
                </p>
                <Link
                  to='/jobs/$id'
                  params={{ id: String(o.job.id) }}
                  className='text-xs text-primary hover:underline'
                >
                  {t('enrichment.openJob', { id: o.job.id })}
                </Link>
              </PopoverContent>
            </Popover>
          </li>
        ))}
      </ul>
      {concluse.length > 0 && (
        <Button
          variant='ghost'
          size='icon'
          className='size-7 shrink-0'
          aria-label={t('enrichment.hideCompleted')}
          title={t('enrichment.hideCompleted')}
          onClick={() =>
            setNascosti(
              new Set([...nascosti, ...concluse.map((o) => o.itemId)])
            )
          }
        >
          <X className='size-4' />
        </Button>
      )}
    </section>
  )
}

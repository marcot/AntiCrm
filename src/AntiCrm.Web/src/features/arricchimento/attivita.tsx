import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  CalendarClock,
  CalendarPlus,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
  Check,
  FastForward,
  ListX,
  Loader2,
  Pause,
  Plus,
  Play,
  RotateCcw,
  Square,
  Trash2,
  X,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe, useUtenti } from '@/stores/auth-store'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { rottaRecord } from '@/lib/record-routes'
import { cn } from '@/lib/utils'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { ActionTooltip } from '@/components/action-tooltip'
import { ConfirmDialog } from '@/components/confirm-dialog'
import {
  Dialog,
  DialogContent,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { GRIGLIA } from '@/components/griglia'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { TestoConLink } from '@/components/testo-con-link'
import { PianificazioneDialog } from '@/features/arricchimento/impostazioni'
import { useOggettoByName } from '@/features/oggetti/api'
import { useViste, useVisteOggetto } from '@/features/entita/viste'
import {
  nomeTipo,
  useEventiJob,
  useTipi,
  type EsitoConteggio,
  type Job,
  type JobItem,
  type Proposta,
} from './api'
import { ValoreProposto } from './valore-proposto'

/** `inline`: barra e conteggio sulla stessa riga (a capo solo se il conteggio non entra), per le celle strette della lista. */
function Avanzamento({ job, inline = false }: { job: Job; inline?: boolean }) {
  const { t } = useI18n()
  const fatti = job.completati + job.falliti + job.saltati
  const pct = job.totale ? Math.round((fatti / job.totale) * 100) : 0
  return (
    <div
      className={
        inline ? 'flex flex-wrap items-center gap-x-2 gap-y-1' : 'grid gap-1'
      }
    >
      <div
        className={cn(
          'h-2 overflow-hidden rounded-full bg-muted',
          inline ? 'min-w-16 flex-1' : 'w-full'
        )}
        role='progressbar'
        aria-valuenow={pct}
        aria-valuemin={0}
        aria-valuemax={100}
        aria-label={t('enrichment.progress')}
      >
        <div
          className={cn(
            'h-full bg-primary transition-all',
            job.falliti > 0 && 'bg-amber-600'
          )}
          style={{ width: `${pct}%` }}
        />
      </div>
      <span className='text-xs text-muted-foreground tabular-nums'>
        {formatNumero(fatti)}/{formatNumero(job.totale)}
        {job.falliti > 0 &&
          ` · ${t('enrichment.failedCount', { count: formatNumero(job.falliti) })}`}
        {job.saltati > 0 &&
          ` · ${t('enrichment.skippedCount', { count: formatNumero(job.saltati) })}`}
      </span>
    </div>
  )
}

function mostraAvanzamento(job: Job) {
  return job.stato === 'InCoda' || job.stato === 'InCorso'
}

const statoJobChiave: Record<Job['stato'], string> = {
  InCoda: 'enrichment.queued',
  InCorso: 'enrichment.inProgress',
  Completato: 'enrichment.completed',
  Fallito: 'enrichment.failed',
  InPausa: 'enrichment.paused',
  Annullato: 'enrichment.cancelled',
}

function outputCompleto(risultato: string | null) {
  if (!risultato) return null
  try {
    return JSON.stringify(JSON.parse(risultato), null, 2)
  } catch {
    return risultato
  }
}

function StatoBadge({ stato }: { stato: Job['stato'] }) {
  const { t } = useI18n()
  const v =
    stato === 'Completato'
      ? 'default'
      : stato === 'Fallito'
        ? 'destructive'
        : stato === 'InPausa'
          ? 'secondary'
          : 'outline'
  return <Badge variant={v}>{t(statoJobChiave[stato])}</Badge>
}

function AzioniJob({ job, onDeleted }: { job: Job; onDeleted?: () => void }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const me = useMe()
  const m = useMutation({
    mutationFn: async (azione: string) =>
      (await api.post<Job>(`/jobs/${job.id}/${azione}`)).data,
    onSuccess: (_d, azione) => {
      qc.invalidateQueries({ queryKey: ['jobs'] })
      if (azione === 'esegui-ora') toast.success(t('enrichment.runNowStarted'))
      if (azione === 'elimina') {
        toast.success(t('enrichment.jobDeleted'))
        onDeleted?.()
      }
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const eliminabile =
    me?.isAdmin === true &&
    ['Completato', 'Fallito', 'Annullato'].includes(job.stato)
  return (
    <>
      <div className='flex flex-wrap gap-1 @5xl:justify-end'>
      {job.inAttesaFino && (job.stato === 'InCoda' || job.stato === 'InCorso') && (
        <ActionTooltip
          label={t('enrichment.runNowHint', {
            ora: formatDataOra(job.inAttesaFino),
          })}
        >
          <Button
            size='sm'
            variant='outline'
            disabled={m.isPending}
            onClick={() => m.mutate('esegui-ora')}
          >
            <FastForward />
            {t('enrichment.runNow')}
          </Button>
        </ActionTooltip>
      )}
      {(job.stato === 'InCoda' || job.stato === 'InCorso') && (
        <Button size='sm' variant='outline' onClick={() => m.mutate('pausa')}>
          <Pause />
          {t('enrichment.pause')}
        </Button>
      )}
      {job.stato === 'InPausa' && (
        <Button
          size='sm'
          variant='outline'
          onClick={() => m.mutate('riprendi')}
        >
          <Play />
          {t('enrichment.resume')}
        </Button>
      )}
      {job.stato === 'Completato' && (
        <Button
          size='icon'
          variant='outline'
          title={t('enrichment.retryJob')}
          aria-label={t('enrichment.retryJob')}
          onClick={() => m.mutate('rifai')}
        >
          <RotateCcw />
        </Button>
      )}
      {job.stato === 'Annullato' && (
        <Button size='sm' variant='outline' onClick={() => m.mutate('riavvia')}>
          <Play />
          {t('enrichment.restart')}
        </Button>
      )}
      {(job.stato === 'Completato' || job.stato === 'Fallito') &&
        job.falliti > 0 && (
          <Button
            size='sm'
            variant='outline'
            onClick={() => m.mutate('riprova')}
          >
            <RotateCcw />
            {t('enrichment.retryFailed')}
          </Button>
        )}
      {['InCoda', 'InCorso', 'InPausa'].includes(job.stato) && (
        <Button size='sm' variant='ghost' onClick={() => m.mutate('annulla')}>
          <Square />
          {t('enrichment.cancel')}
        </Button>
      )}
      {eliminabile && (
        <ActionTooltip label={t('enrichment.deleteJob')}>
          <Button
            size='icon'
            variant='ghost'
            aria-label={t('enrichment.deleteJob')}
            disabled={m.isPending}
            onClick={() => m.mutate('elimina')}
          >
            <Trash2 />
          </Button>
        </ActionTooltip>
      )}
      </div>
    </>
  )
}

/** Ferma tutti i job attivi (in coda, in corso o in pausa) con una sola conferma; i job fermati si possono riavviare. */
function FermaTutti({ attivi }: { attivi: number }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [aperto, setAperto] = useState(false)
  const m = useMutation({
    mutationFn: async () =>
      (await api.post<{ fermati: number }>('/jobs/ferma-tutti')).data,
    onSuccess: (r) => {
      setAperto(false)
      toast.success(
        r.fermati === 1
          ? t('enrichment.stoppedOne')
          : t('enrichment.stoppedMany', { count: r.fermati })
      )
      qc.invalidateQueries({ queryKey: ['jobs'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <>
      <Button
        variant='outline'
        size='sm'
        disabled={attivi === 0}
        onClick={() => setAperto(true)}
      >
        <Square />
        {t('enrichment.stopAll')}
      </Button>
      <ConfirmDialog
        open={aperto}
        onOpenChange={setAperto}
        title={t('enrichment.stopAllTitle')}
        desc={`${attivi === 1 ? t('enrichment.stopOneDescription') : t('enrichment.stopManyDescription', { count: attivi })}. ${t('enrichment.stopDescriptionSuffix')}`}
        confirmText={t('enrichment.stopAll')}
        destructive
        isLoading={m.isPending}
        handleConfirm={() => m.mutate()}
      />
    </>
  )
}

/** Cancella tutti i job e i loro item (solo Admin), senza toccare i dati dell'azienda. */
function CancellaTuttiJobs() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const m = useMutation({
    mutationFn: async () =>
      (await api.post<{ jobItems: number; job: number }>('/jobs/azzera')).data,
    onSuccess: (r) => {
      toast.success(
        t('enrichment.clearedAll', {
          jobs: r.job,
          items: r.jobItems,
        })
      )
      qc.invalidateQueries({ queryKey: ['jobs'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <>
      <Button
        variant='outline'
        size='sm'
        disabled={m.isPending}
        onClick={() => m.mutate()}
      >
        <Trash2 />
        {t('enrichment.clearAllActivities')}
      </Button>
    </>
  )
}

/** Elimina in blocco i job conclusi (solo Admin), lasciando in pace quelli in coda, in corso o in pausa. */
function EliminaConclusi({ conclusi }: { conclusi: number }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const m = useMutation({
    mutationFn: async () =>
      (await api.post<{ jobItems: number; job: number }>('/jobs/azzera-completati'))
        .data,
    onSuccess: (r) => {
      toast.success(
        t('enrichment.clearedFinished', {
          jobs: r.job,
          items: r.jobItems,
        })
      )
      qc.invalidateQueries({ queryKey: ['jobs'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <>
      <Button
        variant='outline'
        size='sm'
        disabled={conclusi === 0 || m.isPending}
        onClick={() => m.mutate()}
      >
        <ListX />
        {t('enrichment.clearFinished')}
      </Button>
    </>
  )
}

function NuovoJobDialog({ onClose }: { onClose: () => void }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: tipi = [] } = useTipi()
  const { data: visteAziende = [] } = useViste('Azienda')
  const { data: visteContatti = [] } = useViste('Contatto')
  const [tipo, setTipo] = useState('')
  const [vistaId, setVistaId] = useState('')
  const monitorConsegna = tipo === 'email.monitor-consegna-outlook'
  const { data: oggettoAttivita } = useOggettoByName(
    monitorConsegna ? 'attivita' : ''
  )
  const oggettoAttivitaId = monitorConsegna
    ? (oggettoAttivita?.oggetto.id ?? 0)
    : 0
  const { data: visteAttivita = [] } = useVisteOggetto(oggettoAttivitaId)
  const tipoSelezionato = tipi.find((x) => x.tipo === tipo)
  const viste = monitorConsegna
    ? visteAttivita
    : tipoSelezionato?.entita === 'Azienda'
      ? visteAziende
      : visteContatti
  const entitaLabel = monitorConsegna
    ? t('planning.activities')
    : tipoSelezionato?.entita === 'Azienda'
      ? t('planning.companies')
      : t('planning.contacts')
  const visteDisponibili = viste.filter((v) => v.id > 0)
  const tipiDisponibili = tipi.filter(
    (x) => x.pianificabile !== false && !x.soloDialog
  )
  const esegui = useMutation({
    mutationFn: async () => {
      const vista = visteDisponibili.find((v) => String(v.id) === vistaId)
      if (!tipo || !vista) throw new Error('Scegli un arricchimento e una vista')
      return (
        await api.post<{ job: Job; stimaSecondi: number }>('/jobs', {
          tipo,
          selezione: { ids: null, query: vista.definizione },
        })
      ).data
    },
    onSuccess: (r) => {
      qc.invalidateQueries({ queryKey: ['jobs'] })
      toast.success(`${t('activities.started')} #${r.job.id}`)
      onClose()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className='sm:max-w-md'>
        <form
          className='grid gap-4'
          onSubmit={(e) => {
            e.preventDefault()
            esegui.mutate()
          }}
        >
          <DialogHeader>
            <DialogTitle>{t('activities.newTitle')}</DialogTitle>
            <p className='text-sm text-muted-foreground'>
              {t('activities.newDescription')}
            </p>
          </DialogHeader>
          <div className='grid gap-1.5'>
            <Label htmlFor='job-nuovo-tipo'>{t('planning.enrichment')}</Label>
            <Select
              value={tipo}
              onValueChange={(value) => {
                setTipo(value)
                setVistaId('')
              }}
            >
              <SelectTrigger id='job-nuovo-tipo'>
                <SelectValue placeholder={t('planning.choose')} />
              </SelectTrigger>
              <SelectContent>
                {tipiDisponibili.map((x) => (
                  <SelectItem key={x.tipo} value={x.tipo}>
                    {x.nome}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='job-nuovo-vista'>
              {t('planning.viewFor', { entity: entitaLabel })}
            </Label>
            <Select value={vistaId} onValueChange={setVistaId}>
              <SelectTrigger id='job-nuovo-vista'>
                <SelectValue
                  placeholder={
                    visteDisponibili.length
                      ? t('planning.choose')
                      : t('planning.noSavedViews')
                  }
                />
              </SelectTrigger>
              <SelectContent>
                {visteDisponibili.map((v) => (
                  <SelectItem key={v.id} value={String(v.id)}>
                    {v.nome}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <DialogFooter>
            <Button type='button' variant='outline' onClick={onClose}>
              {t('planning.cancel')}
            </Button>
            <Button type='submit' disabled={!tipo || !vistaId || esegui.isPending}>
              {esegui.isPending && <Loader2 className='animate-spin' />}
              {t('activities.start')}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function JobsPage() {
  const { t } = useI18n()
  const { data: tipi } = useTipi()
  const { nome } = useUtenti()
  const me = useMe()
  const [pianifica, setPianifica] = useState(false)
  const [nuovo, setNuovo] = useState(false)
  const [page, setPage] = useState(1)
  const [tipoJob, setTipoJob] = useState('all')
  useEventiJob(0)
  const { data } = useQuery({
    queryKey: ['jobs', 'lista', page, tipoJob],
    queryFn: async () =>
      (
        await api.get<{ total: number; jobs: Job[]; conclusi: number }>('/jobs', {
          params: { page, tipo: tipoJob === 'all' ? undefined : tipoJob },
        })
      ).data,
    refetchInterval: 5000,
  })
  const jobs = data?.jobs ?? []
  const attivi = jobs.filter((j) =>
    ['InCoda', 'InCorso', 'InPausa'].includes(j.stato)
  ).length
  const pagine = Math.max(1, Math.ceil((data?.total ?? 0) / 50))
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle
          title={t('nav.activities')}
          desc={t('enrichment.activitiesDescription')}
        >
          <Button size='sm' onClick={() => setNuovo(true)}>
            <Plus />
            {t('activities.newJob')}
          </Button>
          {me?.isAdmin && (
            <Button size='sm' onClick={() => setPianifica(true)}>
              <CalendarPlus />
              {t('activities.schedule')}
            </Button>
          )}
          <FermaTutti attivi={attivi} />
          {me?.isAdmin === true && (
            <EliminaConclusi conclusi={data?.conclusi ?? 0} />
          )}
          {me?.isAdmin === true && <CancellaTuttiJobs />}
        </PageTitle>
        {nuovo && <NuovoJobDialog onClose={() => setNuovo(false)} />}
        {pianifica && (
          <PianificazioneDialog p={null} onClose={() => setPianifica(false)} />
        )}
        <div className='flex items-center gap-2'>
          <Label htmlFor='jobs-filtro-tipo'>{t('activities.filterByType')}</Label>
          <Select
            value={tipoJob}
            onValueChange={(value) => {
              setTipoJob(value)
              setPage(1)
            }}
          >
            <SelectTrigger id='jobs-filtro-tipo' className='w-64'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value='all'>{t('activities.allJobTypes')}</SelectItem>
              {(tipi ?? []).map((tipo) => (
                <SelectItem key={tipo.tipo} value={tipo.tipo}>
                  {tipo.nome}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <div className={GRIGLIA.contenitore}>
          <Table className={GRIGLIA.tabella}>
            <TableHeader className={GRIGLIA.intestazione}>
              <TableRow>
                <TableHead scope='col' className='w-[26%]'>
                  {t('enrichment.title')}
                </TableHead>
                <TableHead scope='col' className='w-48'>
                  {t('enrichment.frequency')}
                </TableHead>
                <TableHead scope='col' className='w-60'>
                  {t('enrichment.statusAndProgress')}
                </TableHead>
                <TableHead scope='col'>{t('enrichment.result')}</TableHead>
                <TableHead scope='col' className='w-40'>
                  <span className='sr-only'>{t('enrichment.actions')}</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody className={GRIGLIA.corpo}>
              {jobs.map((j) => (
                <TableRow key={j.id} className={GRIGLIA.riga}>
                  <TableCell className={GRIGLIA.cella}>
                    <div className='flex flex-wrap items-baseline gap-x-2'>
                      <Link
                        to='/jobs/$id'
                        params={{ id: String(j.id) }}
                        className='text-primary tabular-nums hover:underline'
                      >
                        #{j.id}
                      </Link>
                      <span className='font-medium'>
                        {nomeTipo(tipi, j.tipo)}
                      </span>
                    </div>
                    <div className='text-xs text-muted-foreground'>
                      {j.descrizione}
                    </div>
                    {j.record && (
                      <Link
                        to={rottaRecord(j.record.entita)}
                        params={{ id: String(j.record.id) }}
                        className='text-xs text-primary hover:underline'
                      >
                        {j.record.nome}
                      </Link>
                    )}
                  </TableCell>
                  <TableCell className={cn(GRIGLIA.cella, 'text-xs')}>                    {j.frequenzaGiorni && (
                      <div className='grid gap-1'>
                        <span className='inline-flex items-center gap-1 text-muted-foreground'>
                          <CalendarClock className='size-3' aria-hidden />
                          {t('planning.frequency', { count: j.frequenzaGiorni })}
                        </span>
                        {j.prossimaEsecuzione && (
                          <span className='inline-flex items-center gap-1 text-muted-foreground tabular-nums'>
                            <ChevronRight className='size-3' aria-hidden />
                            {(() => {
                              const next = new Date(j.prossimaEsecuzione).getTime()
                              const now = Date.now()
                              const diffGiorni = Math.ceil((next - now) / 86_400_000)
                              if (diffGiorni < 0) return t('planning.nextRunPast')
                              if (diffGiorni === 0) return t('planning.nextRunToday')
                              return t('planning.nextRunIn', { count: diffGiorni })
                            })()}
                          </span>
                        )}
                      </div>
                    )}
                  </TableCell>
                  <TableCell className={GRIGLIA.cella}>
                    <StatoBadge stato={j.stato} />
                    {j.motivoPausa && (
                      <div className='mt-1 text-xs text-muted-foreground'>
                        {j.motivoPausa}
                      </div>
                    )}
                    {mostraAvanzamento(j) && (
                      <div className='mt-2 max-w-56'>
                        <Avanzamento job={j} inline />
                      </div>
                    )}
                    <div className='mt-1 text-xs text-muted-foreground'>
                      {nome(j.utenteId)} · {formatDataOra(j.creatoIl)}
                    </div>
                  </TableCell>
                  <TableCell
                    className={cn(
                      GRIGLIA.cella,
                      'text-[90%]',
                      j.livello === 'errore' && 'text-destructive',
                      j.livello === 'avviso' &&
                        'text-amber-700 dark:text-amber-400'
                    )}
                  >
                    <TestoConLink testo={j.esito} />
                  </TableCell>
                  <TableCell className={GRIGLIA.cella}>
                    <AzioniJob job={j} />
                  </TableCell>
                </TableRow>
              ))}
              {jobs.length === 0 && (
                <TableRow className={GRIGLIA.riga}>
                  <TableCell
                    colSpan={4}
                    className={cn(
                      GRIGLIA.cella,
                      'text-center text-muted-foreground'
                    )}
                  >
                    {t('enrichment.noActivities')}
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </div>
        {pagine > 1 && (
          <div className='flex items-center justify-end gap-2 text-sm'>
            <span className='text-muted-foreground'>
              {t('enrichment.activitiesCount', {
                count: formatNumero(data?.total ?? 0),
              })}
            </span>
            <Button
              variant='outline'
              size='icon'
              className='size-8'
              disabled={page <= 1}
              onClick={() => setPage(1)}
              aria-label={t('enrichment.firstPage')}
              title={t('enrichment.firstPage')}
            >
              <ChevronsLeft />
            </Button>
            <Button
              variant='outline'
              size='sm'
              disabled={page <= 1}
              onClick={() => setPage(page - 1)}
            >
              {t('enrichment.previousPage')}
            </Button>
            <span>
              {page} / {pagine}
            </span>
            <Button
              variant='outline'
              size='sm'
              disabled={page >= pagine}
              onClick={() => setPage(page + 1)}
            >
              {t('enrichment.nextPage')}
            </Button>
            <Button
              variant='outline'
              size='icon'
              className='size-8'
              disabled={page >= pagine}
              onClick={() => setPage(pagine)}
              aria-label={t('enrichment.lastPage')}
              title={t('enrichment.lastPage')}
            >
              <ChevronsRight />
            </Button>
          </div>
        )}
      </Main>
    </>
  )
}

const statiItem: Record<JobItem['stato'], string> = {
  InCoda: 'enrichment.queued',
  InCorso: 'enrichment.inProgress',
  Completato: 'enrichment.done',
  Fallito: 'enrichment.failed',
  Saltato: 'enrichment.skipped',
  Annullato: 'enrichment.cancelled',
}

const colorePunto: Record<string, string> = {
  errore: 'bg-red-600',
  avviso: 'bg-amber-500',
}

const coloreTesto: Record<string, string> = {
  errore: 'text-red-700 dark:text-red-400',
  avviso: 'text-amber-700 dark:text-amber-400',
}

function PuntoEsito({ livello }: { livello: string | null }) {
  return (
    <span
      className={cn(
        'size-2 shrink-0 rounded-full bg-slate-400 dark:bg-slate-500',
        livello && colorePunto[livello]
      )}
      aria-hidden
    />
  )
}

/**
 * Tabella riassuntiva della scheda del job: quanti item per ogni esito esplicito, così le difficoltà
 * ricorrenti si vedono a colpo d'occhio. Un clic filtra l'elenco qui sotto su quell'esito.
 */
function RiepilogoEsiti({
  esiti,
  totale,
  filtro,
  onFiltro,
  azioniPerEsito,
  onDecidi,
  decidiInCorso,
}: {
  esiti: EsitoConteggio[]
  totale: number
  filtro: string | null
  onFiltro: (codice: string | null) => void
  azioniPerEsito: Map<string, number[]>
  onDecidi: (ids: number[], azione: 'applica' | 'rifiuta') => void
  decidiInCorso: boolean
}) {
  const { t } = useI18n()
  const conEsito = esiti.reduce((s, e) => s + e.numero, 0)
  const pendenti = Math.max(0, totale - conEsito)
  return (
    <section className='grid gap-2' aria-labelledby='esiti-titolo'>
      <h2 id='esiti-titolo' className='font-medium'>
        {t('enrichment.summary')}
      </h2>
      <div className='overflow-x-auto rounded-md border'>
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead scope='col'>{t('enrichment.result')}</TableHead>
              <TableHead scope='col' className='w-24'>
                {t('enrichment.number')}
              </TableHead>
              <TableHead scope='col' className='w-24 text-end'>
                <span className='sr-only'>{t('suggestions.actions')}</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {esiti.map((e) => (
              <TableRow
                key={e.codice}
                className={cn(filtro === e.codice && 'bg-muted')}
              >
                <TableCell>
                  <button
                    type='button'
                    aria-pressed={filtro === e.codice}
                    title={
                      filtro === e.codice
                        ? t('enrichment.removeFilter')
                        : t('enrichment.onlyRecords')
                    }
                    onClick={() =>
                      onFiltro(filtro === e.codice ? null : e.codice)
                    }
                    className='inline-flex items-center gap-2 text-start hover:underline'
                  >
                    <PuntoEsito livello={e.livello} />
                    <span
                      className={e.livello ? coloreTesto[e.livello] : undefined}
                    >
                      {e.etichetta ?? e.codice}
                    </span>
                  </button>
                </TableCell>
                <TableCell className='tabular-nums'>
                  {formatNumero(e.numero)}
                </TableCell>
                <TableCell className='text-end'>
                  <AzioniProposteRiepilogo
                    ids={azioniPerEsito.get(e.codice) ?? []}
                    onDecidi={onDecidi}
                    disabled={decidiInCorso}
                  />
                </TableCell>
              </TableRow>
            ))}
            {pendenti > 0 && (
              <TableRow>
                <TableCell>
                  <span className='inline-flex items-center gap-2 text-muted-foreground'>
                    <PuntoEsito livello={null} />
                    {t('enrichment.inProgressOrQueued')}
                  </span>
                </TableCell>
                <TableCell className='text-muted-foreground tabular-nums'>
                  {formatNumero(pendenti)}
                </TableCell>
                <TableCell />
              </TableRow>
            )}
            {esiti.length === 0 && pendenti === 0 && (
              <TableRow>
                <TableCell
                  colSpan={3}
                  className='text-center text-muted-foreground'
                >
                  {t('enrichment.noItems')}
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </div>
    </section>
  )
}

function AzioniProposteRiepilogo({
  ids,
  onDecidi,
  disabled,
}: {
  ids: number[]
  onDecidi: (ids: number[], azione: 'applica' | 'rifiuta') => void
  disabled: boolean
}) {
  const { t } = useI18n()
  if (ids.length === 0) return null
  return (
    <div className='flex justify-end gap-1'>
      <ActionTooltip label={t('suggestions.apply')}>
        <Button
          type='button'
          size='icon'
          variant='ghost'
          aria-label={t('suggestions.apply')}
          onClick={() => onDecidi(ids, 'applica')}
          disabled={disabled}
        >
          <Check />
        </Button>
      </ActionTooltip>
      <ActionTooltip label={t('suggestions.reject')}>
        <Button
          type='button'
          size='icon'
          variant='ghost'
          aria-label={t('suggestions.reject')}
          onClick={() => onDecidi(ids, 'rifiuta')}
          disabled={disabled}
        >
          <X />
        </Button>
      </ActionTooltip>
    </div>
  )
}

function RiepilogoConProposte({
  testo,
  proposte,
  jobId,
}: {
  testo: string | null
  proposte: Proposta[]
  jobId: number
}) {
  if (proposte.length === 0 || !testo) return <TestoConLink testo={testo} />
  const match = /\b\d+\s+propost(?:a|e)\b/i.exec(testo)
  if (!match || match.index === undefined) return <TestoConLink testo={testo} />
  const prima = testo.slice(0, match.index)
  const dopo = testo.slice(match.index + match[0].length)
  return (
    <>
      <TestoConLink testo={prima} />
      <Link
        to='/suggestions'
        search={{
          job: jobId,
          proposta: proposte.length === 1 ? proposte[0].id : undefined,
        }}
        className='text-primary underline decoration-primary/50 underline-offset-2 hover:decoration-primary'
      >
        {match[0]}
      </Link>
      <TestoConLink testo={dopo} />
    </>
  )
}

/** Esito «Da confermare» (dato-incerto, tassonomia lato API). */
const ESITO_DA_CONFERMARE = 'dato-incerto'

/** Le proposte di un item «Da confermare»: una per riga, con conferma o annullamento singolo. */
function ProposteDaConfermare({
  proposte,
  onDecidi,
  disabled,
}: {
  proposte: Proposta[]
  onDecidi: (ids: number[], azione: 'applica' | 'rifiuta') => void
  disabled: boolean
}) {
  const { t } = useI18n()
  if (proposte.length === 0) return null
  return (
    <ul className='mt-2 grid gap-1.5'>
      {proposte.map((p) => (
        <li
          key={p.id}
          className='flex items-start justify-between gap-2 rounded-md border bg-background p-2'
        >
          <div className='min-w-0 text-xs'>
            <div className='font-medium'>
              <ValoreProposto campo={p.campo} valore={p.valoreProposto} />
            </div>
            <div className='text-muted-foreground'>
              {t('suggestions.confidence')}: {p.confidenza}
            </div>
          </div>
          <div className='flex shrink-0 gap-1'>
            <Button
              size='sm'
              variant='outline'
              className='h-7 gap-1.5 px-2 text-[0.75rem]'
              onClick={() => onDecidi([p.id], 'applica')}
              disabled={disabled}
            >
              <Check className='size-3.5' />
              {t('enrichment.confirmProposal')}
            </Button>
            <Button
              size='sm'
              variant='outline'
              className='h-7 gap-1.5 px-2 text-[0.75rem]'
              onClick={() => onDecidi([p.id], 'rifiuta')}
              disabled={disabled}
            >
              <X className='size-3.5' />
              {t('enrichment.cancelProposal')}
            </Button>
          </div>
        </li>
      ))}
    </ul>
  )
}

export function JobPage({ id }: { id: number }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const { data: tipi } = useTipi()
  const [page, setPage] = useState(1)
  const [esito, setEsito] = useState<string | null>(null)
  useEventiJob(id)
  const { data } = useQuery({
    queryKey: ['jobs', id, page, esito],
    queryFn: async () =>
      (
        await api.get<{
          job: Job
          total: number
          items: JobItem[]
          esiti: EsitoConteggio[]
        }>(`/jobs/${id}`, { params: { page, esito: esito ?? undefined } })
      ).data,
    refetchInterval: (q) =>
      q.state.data && ['InCoda', 'InCorso'].includes(q.state.data.job.stato)
        ? 3000
        : false,
  })
  const { data: proposteData } = useQuery({
    queryKey: ['proposte', 'job', id],
    queryFn: async () =>
      (
        await api.get<{ total: number; rows: Proposta[] }>('/proposte', {
          params: { jobId: id },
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
            ? t('suggestions.applied', { count: r.ok })
            : t('suggestions.rejected', { count: r.ok })
        )
      qc.invalidateQueries({ queryKey: ['proposte'] })
      qc.invalidateQueries({ queryKey: ['jobs', id] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const job = data?.job
  const pagine = Math.max(1, Math.ceil((data?.total ?? 0) / 100))
  const dettaglio = rottaRecord(job?.entita ?? 'Contatto')
  const filtro = data?.esiti.find((e) => e.codice === esito)
  const cambiaFiltro = (codice: string | null) => {
    setEsito(codice)
    setPage(1)
  }
  const propostePerItem = new Map<number, Proposta[]>()
  for (const p of proposteData?.rows ?? []) {
    const itemId =
      p.jobItemId ??
      data?.items.find((item) => item.entitaId === p.entitaId)?.id
    if (itemId === undefined) continue
    const esistenti = propostePerItem.get(itemId) ?? []
    esistenti.push(p)
    propostePerItem.set(itemId, esistenti)
  }
  const propostePerEsito = new Map<string, number[]>()
  for (const [itemId, proposte] of propostePerItem) {
    const codice = data?.items.find((item) => item.id === itemId)?.esito
    if (!codice) continue
    const ids = propostePerEsito.get(codice) ?? []
    ids.push(...proposte.map((p) => p.id))
    propostePerEsito.set(codice, ids)
  }
  const decidiProposte = (ids: number[], azione: 'applica' | 'rifiuta') =>
    decidi.mutate({ ids, azione })
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        {job && (
          <>
            <PageTitle
              title={`${nomeTipo(tipi, job.tipo)} · job #${job.id}`}
              desc={job.descrizione ?? ''}
            >
              <AzioniJob
                job={job}
                onDeleted={() => navigate({ to: '/jobs' })}
              />
            </PageTitle>
            <div className='flex flex-wrap items-center gap-4'>
              <StatoBadge stato={job.stato} />
              {mostraAvanzamento(job) && (
                <div className='w-80'>
                  <Avanzamento job={job} />
                </div>
              )}
              <Link
                to='/suggestions'
                search={{ job: job.id }}
                className='text-sm text-primary hover:underline'
              >
                {t('enrichment.proposalsForJob')}
              </Link>
            </div>
            <div className='text-xs text-muted-foreground'>
              {t('enrichment.created', { date: formatDataOra(job.creatoIl) })}
              {job.avviatoIl && (
                <>
                  {' '}
                  ·{' '}
                  {t('enrichment.started', {
                    date: formatDataOra(job.avviatoIl),
                  })}
                </>
              )}
              {job.finitoIl && (
                <>
                  {' '}
                  ·{' '}
                  {t('enrichment.finished', {
                    date: formatDataOra(job.finitoIl),
                  })}
                </>
              )}
            </div>
            {job.motivoPausa && (
              <Alert>
                <AlertDescription>{job.motivoPausa}</AlertDescription>
              </Alert>
            )}
            <RiepilogoEsiti
              esiti={data.esiti}
              totale={job.totale}
              filtro={esito}
              onFiltro={cambiaFiltro}
              azioniPerEsito={propostePerEsito}
              onDecidi={decidiProposte}
              decidiInCorso={decidi.isPending}
            />
            {esito && (
              <div className='flex items-center gap-2 text-sm'>
                <span className='text-muted-foreground'>
                  {t('enrichment.filter')}:{' '}
                  <span className='text-foreground'>
                    {filtro?.etichetta ?? esito}
                  </span>{' '}
                  ({formatNumero(data.total)})
                </span>
                <Button
                  variant='ghost'
                  size='sm'
                  onClick={() => cambiaFiltro(null)}
                >
                  {t('enrichment.showAll')}
                </Button>
              </div>
            )}
            <div className={GRIGLIA.contenitore}>
              <Table className={GRIGLIA.tabella}>
                <TableHeader className={GRIGLIA.intestazione}>
                  <TableRow>
                    <TableHead scope='col' className='w-[24%]'>
                      {t('common.record')}
                    </TableHead>
                    <TableHead scope='col' className='w-44'>
                      {t('enrichment.result')}
                    </TableHead>
                    <TableHead scope='col'>{t('enrichment.detail')}</TableHead>
                    <TableHead scope='col' className='w-52'>
                      {t('enrichment.times')}
                    </TableHead>

                  </TableRow>
                </TableHeader>
                <TableBody className={GRIGLIA.corpo}>
                  {data.items.map((i) => (
                    <TableRow key={i.id} className={GRIGLIA.riga}>
                      <TableCell className={GRIGLIA.cella}>
                        <Link
                          to={dettaglio}
                          params={{ id: String(i.entitaId) }}
                          className='text-primary hover:underline'
                        >
                          {i.nome}
                        </Link>
                      </TableCell>
                      <TableCell className={GRIGLIA.cella}>
                        <span
                          className={cn(
                            'inline-flex items-center gap-2 font-medium',
                            i.esitoLivello
                              ? coloreTesto[i.esitoLivello]
                              : undefined
                          )}
                        >
                          <PuntoEsito livello={i.esitoLivello} />
                          {i.esitoEtichetta ?? t(statiItem[i.stato])}
                        </span>
                        {i.tentativi > 0 && (
                          <div className='text-xs text-muted-foreground'>
                            {t('enrichment.attempts', { count: i.tentativi })}
                          </div>
                        )}
                      </TableCell>
                      <TableCell
                        className={cn(
                          GRIGLIA.cella,
                          'text-[90%]',
                          i.esitoLivello === 'errore' && 'text-destructive',
                          i.esitoLivello === 'avviso' &&
                            'text-amber-700 dark:text-amber-400'
                        )}
                      >
                        <RiepilogoConProposte
                          testo={i.riepilogo ?? i.errore}
                          proposte={propostePerItem.get(i.id) ?? []}
                          jobId={id}
                        />
                        {i.esito === ESITO_DA_CONFERMARE ? (
                          <ProposteDaConfermare
                            proposte={propostePerItem.get(i.id) ?? []}
                            onDecidi={decidiProposte}
                            disabled={decidi.isPending}
                          />
                        ) : propostePerItem.get(i.id)?.length ? (
                          <div className='mt-2 flex items-center gap-1'>
                            <Button
                              size='sm'
                              variant='outline'
                              className='h-7 gap-1.5 px-2 text-[0.75rem]'
                              onClick={() =>
                                decidi.mutate({
                                  ids: propostePerItem
                                    .get(i.id)!
                                    .map((p) => p.id),
                                  azione: 'applica',
                                })
                              }
                              disabled={decidi.isPending}
                            >
                              <Check className='size-3.5' />
                              {t('suggestions.apply')}
                            </Button>
                            <Button
                              size='sm'
                              variant='outline'
                              className='h-7 gap-1.5 px-2 text-[0.75rem]'
                              onClick={() =>
                                decidi.mutate({
                                  ids: propostePerItem
                                    .get(i.id)!
                                    .map((p) => p.id),
                                  azione: 'rifiuta',
                                })
                              }
                              disabled={decidi.isPending}
                            >
                              <X className='size-3.5' />
                              {t('suggestions.reject')}
                            </Button>
                          </div>
                        ) : null}
                        {i.risultato && (
                          <details className='mt-2 rounded-md border bg-muted/50 p-2'>
                            <summary className='cursor-pointer text-xs font-medium text-muted-foreground'>
                              {t('enrichment.fullResult')}
                            </summary>
                            <pre className='mt-2 max-h-80 overflow-auto text-xs break-words whitespace-pre-wrap'>
                              {outputCompleto(i.risultato)}
                            </pre>
                          </details>
                        )}
                      </TableCell>

                      <TableCell
                        className={cn(
                          GRIGLIA.cella,
                          'text-xs text-muted-foreground tabular-nums'
                        )}
                      >
                        <div>
                          {t('enrichment.started', {
                            date: formatDataOra(i.avviatoIl),
                          })}
                        </div>
                        <div>
                          {t('enrichment.finished', {
                            date: formatDataOra(i.finitoIl),
                          })}
                        </div>
                      </TableCell>
                    </TableRow>
                  ))}
                  {data.items.length === 0 && (
                    <TableRow className={GRIGLIA.riga}>
                      <TableCell
                        colSpan={4}
                        className={cn(
                          GRIGLIA.cella,
                          'text-center text-muted-foreground'
                        )}
                      >
                        {t('enrichment.noMatchingRecords')}
                      </TableCell>
                    </TableRow>
                  )}
                </TableBody>
              </Table>
            </div>
            {pagine > 1 && (
              <div className='flex items-center justify-end gap-2 text-sm'>
                <Button
                  variant='outline'
                  size='icon'
                  className='size-8'
                  disabled={page <= 1}
                  onClick={() => setPage(1)}
                  aria-label={t('enrichment.firstPage')}
                  title={t('enrichment.firstPage')}
                >
                  <ChevronsLeft />
                </Button>
                <Button
                  variant='outline'
                  size='sm'
                  disabled={page <= 1}
                  onClick={() => setPage(page - 1)}
                >
                  {t('enrichment.previousPage')}
                </Button>
                <span>
                  {page} / {pagine}
                </span>
                <Button
                  variant='outline'
                  size='sm'
                  disabled={page >= pagine}
                  onClick={() => setPage(page + 1)}
                >
                  {t('enrichment.nextPage')}
                </Button>
                <Button
                  variant='outline'
                  size='icon'
                  className='size-8'
                  disabled={page >= pagine}
                  onClick={() => setPage(pagine)}
                  aria-label={t('enrichment.lastPage')}
                  title={t('enrichment.lastPage')}
                >
                  <ChevronsRight />
                </Button>
              </div>
            )}
          </>
        )}
      </Main>
    </>
  )
}

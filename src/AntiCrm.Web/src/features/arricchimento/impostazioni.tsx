import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  CalendarClock,
  Loader2,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Save,
  Square,
  Trash2,
} from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { cn } from '@/lib/utils'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import {
  Dialog,
  DialogContent,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { GRIGLIA } from '@/components/griglia'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { useViste, useVisteOggetto } from '@/features/entita/viste'
import { useOggettoByName } from '@/features/oggetti/api'
import { useMe } from '@/stores/auth-store'
import { nomeTipo, useTipi } from './api'

type Limiti = {
  smtp: number
  linkedIn: number
  llm: number
  web: number
  linkedInGiornaliero: number
  workers: number
  referentiPerAzienda: number
  tentativi: number
  attesaRitentativoSecondi: number
  itemBloccatoMinuti: number
  linkedInRicercheGiornaliere: number
  linkedInProfiliGiornalieri: number
  linkedInRicercheOrarie: number
  linkedInProfiliOrari: number
}
type Profilo = {
  id: 'prudente' | 'standard' | 'potente'
  workers: number
  smtp: number
  web: number
  llm: number
}
type Impostazioni = {
  soglie: Record<string, number | null>
  limiti: Limiti
  /** Elementi LinkedIn avviati oggi (UTC) dall'account più attivo: il budget è per account. */
  linkedinOggi: number
  /**
   * Uso LinkedIn oggi per utente: elementi (totale, job, singolo, per tipo), richieste di rete per tipo e, per il tetto
   * orario, ricerche e profili dell'ora UTC corrente.
   */
  linkedinUso: Array<{
    utenteId: string
    totale: number
    job: number
    singolo: number
    perTipo: Record<string, number>
    ricerche: number
    profili: number
    altre: number
    ricercheOra: number
    profiliOra: number
  }>
  predefiniti: Limiti
  profili: Profilo[]
  cpu: number
  proxyEmailPubblici: boolean
  indovinaEmailPrincipale: boolean
  classificaTipoAutomatico: boolean
  numeroProxyEmail: number
  minimoProxySpamhaus: number
  monitorInvioOutlookMinuti: number
  verificaProxySpamhaus: boolean
  /** Stato del pool dei proxy SOCKS5: null se il pool in uso non lo espone. */
  proxyPool: {
    caricato: boolean
    pronti: number
    inCorso: boolean
    ultimoRefresh: string | null
    errore: string | null
  } | null
  spamhaus: {
    mascherato: string | null
    configurato: boolean
    origine: string
  }
}
type Pianificazione = {
  id: number
  nome: string
  tipo: string
  vistaId: number
  oggettoCustomId?: number | null
  frequenzaGiorni: number
  attiva: boolean
  ultimaEsecuzione: string | null
  jobAttivoId?: number | null
  statoJob?: 'InCoda' | 'InCorso' | 'InPausa' | null
  pianificabile?: boolean
}

const statoPianificazione = {
  InCoda: 'planning.queued',
  InCorso: 'planning.running',
  InPausa: 'planning.paused',
} as const

/** Proxy validi pronti adesso, ricerca in corso e ultimo aggiornamento del pool. */
function StatoPoolProxy({
  pool,
  richiesti,
}: {
  pool: NonNullable<Impostazioni['proxyPool']>
  richiesti: number
}) {
  const { t } = useI18n()
  return (
    <div className='mt-1 grid gap-0.5 text-sm' aria-live='polite'>
      <div className='flex flex-wrap items-center gap-2'>
        <Badge variant={pool.pronti > 0 ? 'secondary' : 'outline'}>
          {t('enrichment.proxyPoolReady', {
            pronti: formatNumero(pool.pronti),
            richiesti: formatNumero(richiesti),
          })}
        </Badge>
        {pool.inCorso && (
          <span className='inline-flex items-center gap-1 text-xs text-muted-foreground'>
            <Loader2 className='size-3 animate-spin' />
            {t('enrichment.proxyPoolSearching')}
          </span>
        )}
      </div>
      <p className='text-xs text-muted-foreground'>
        {!pool.caricato && !pool.inCorso
          ? t('enrichment.proxyPoolNotLoaded')
          : pool.ultimoRefresh
            ? t('enrichment.proxyPoolLastRefresh', {
                data: formatDataOra(pool.ultimoRefresh),
              })
            : null}
      </p>
      {pool.errore && !pool.inCorso && (
        <p className='text-xs text-destructive'>{pool.errore}</p>
      )}
    </div>
  )
}

/**
 * Aiuto per ogni soglia: cosa misura la confidenza del tipo e cosa cambia lasciandola vuota.
 * La chiave è il codice del tipo di arricchimento (IArricchimento.Tipo).
 */
const spiegazioniSoglia: Record<string, string> = {
  'email.indovina': 'enrichment.threshold.emailGuess',
  'azienda.email-personale': 'enrichment.threshold.personalEmail',
  'linkedin.cerca-contatto': 'enrichment.threshold.linkedinSearch',
  'linkedin.importa-profilo': 'enrichment.threshold.linkedinImport',
  'linkedin.verifica-impiego': 'enrichment.threshold.employment',
  'azienda.verifica-sito': 'enrichment.threshold.site',
  'azienda.trova-linkedin': 'enrichment.threshold.linkedinCompany',
  'azienda.trova-sito-da-linkedin': 'enrichment.threshold.companySite',
  'azienda.trova-referenti': 'enrichment.threshold.contacts',
  'azienda.profilo': 'enrichment.threshold.profile',
}

export function ImpostazioniArricchimentoPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: tipi = [] } = useTipi()
  const { data } = useQuery({
    queryKey: ['admin', 'arricchimenti'],
    queryFn: async () =>
      (await api.get<Impostazioni>('/admin/arricchimenti')).data,
    // Il conteggio delle richieste LinkedIn di oggi cambia man mano che i job lavorano; durante la ricerca
    // dei proxy il numero di quelli validi si aggiorna più spesso.
    refetchInterval: (q) => (q.state.data?.proxyPool?.inCorso ? 3_000 : 30_000),
  })
  const [soglie, setSoglie] = useState<Record<string, string>>({})
  const [limiti, setLimiti] = useState<Limiti | null>(null)
  const [proxyEmailPubblici, setProxyEmailPubblici] = useState(false)
  const [indovinaEmailPrincipale, setIndovinaEmailPrincipale] = useState(true)
  const [classificaTipoAutomatico, setClassificaTipoAutomatico] = useState(true)
  const [numeroProxyEmail, setNumeroProxyEmail] = useState(20)
  const [minimoProxySpamhaus, setMinimoProxySpamhaus] = useState(10)
  const [monitorInvioOutlookMinuti, setMonitorInvioOutlookMinuti] = useState(60)
  const [verificaProxySpamhaus, setVerificaProxySpamhaus] = useState(false)
  const [spamhausChiave, setSpamhausChiave] = useState('')
  const [spamhausChiaveModificata, setSpamhausChiaveModificata] = useState(false)
  // Il form si popola una sola volta dal server: la query si ricarica ogni 30 secondi (contatori LinkedIn)
  // e non deve cancellare le modifiche in corso. Il confronto avviene durante il render, non in un effect.
  const [caricato, setCaricato] = useState(false)
  if (data && !caricato) {
    setCaricato(true)
    setSoglie(
      Object.fromEntries(
        Object.entries(data.soglie).map(([k, v]) => [
          k,
          v === null ? '' : String(v),
        ])
      )
    )
    setLimiti(data.limiti)
    setProxyEmailPubblici(data.proxyEmailPubblici)
    setIndovinaEmailPrincipale(data.indovinaEmailPrincipale)
    setClassificaTipoAutomatico(data.classificaTipoAutomatico ?? true)
    setNumeroProxyEmail(data.numeroProxyEmail)
    setMinimoProxySpamhaus(data.minimoProxySpamhaus)
    setMonitorInvioOutlookMinuti(data.monitorInvioOutlookMinuti ?? 60)
    setVerificaProxySpamhaus(data.verificaProxySpamhaus)
    setSpamhausChiave('')
    setSpamhausChiaveModificata(false)
  }

  const salva = useMutation({
    mutationFn: async () =>
      api.put('/admin/arricchimenti', {
        soglie: Object.fromEntries(
          Object.entries(soglie).map(([k, v]) => [
            k,
            v.trim() === '' ? null : Number(v),
          ])
        ),
        limiti,
        proxyEmailPubblici,
        indovinaEmailPrincipale,
        classificaTipoAutomatico,
        numeroProxyEmail,
        minimoProxySpamhaus,
        monitorInvioOutlookMinuti,
        verificaProxySpamhaus,
        chiaveSpamhaus: spamhausChiaveModificata ? spamhausChiave : undefined,
      }),
    onSuccess: () => {
      setSpamhausChiave('')
      setSpamhausChiaveModificata(false)
      toast.success(t('enrichment.settingsSaved'))
      qc.invalidateQueries({ queryKey: ['admin', 'arricchimenti'] })
      qc.invalidateQueries({ queryKey: ['arricchimenti', 'tipi'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const rigeneraProxy = useMutation({
    mutationFn: async () => api.post('/admin/arricchimenti/proxy/rigenera'),
    onSuccess: () => {
      toast.success(t('enrichment.regenerateProxiesStarted'))
      qc.invalidateQueries({ queryKey: ['admin', 'arricchimenti'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const tipiConSoglia = tipi.filter((t) => t.tipo in (data?.soglie ?? {}))
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle
          title={t('enrichment.settingsTitle')}
          desc={t('enrichment.settingsDescription')}
        >
          <Button
            onClick={() => salva.mutate()}
            disabled={salva.isPending || !limiti}
          >
            <Save />
            {t('common.save')}
          </Button>
        </PageTitle>

        <div className='grid gap-4'>
          <Card>
            <CardHeader>
              <CardTitle>
                <h2>{t('enrichment.primaryContact')}</h2>
              </CardTitle>
            </CardHeader>
            <CardContent>
              <div className='flex items-start justify-between gap-4'>
                <div className='grid gap-1'>
                  <Label htmlFor='indovina-email-principale'>
                    {t('enrichment.indovinaPrincipale')}
                  </Label>
                  <p className='text-xs text-muted-foreground'>
                    {t('enrichment.indovinaPrincipaleDescription')}
                  </p>
                </div>
                <Switch
                  id='indovina-email-principale'
                  checked={indovinaEmailPrincipale}
                  onCheckedChange={setIndovinaEmailPrincipale}
                />
              </div>
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>
                <h2>{t('enrichment.companyType')}</h2>
              </CardTitle>
            </CardHeader>
            <CardContent>
              <div className='flex items-start justify-between gap-4'>
                <div className='grid gap-1'>
                  <Label htmlFor='classifica-tipo-automatico'>
                    {t('enrichment.classifyTypeAuto')}
                  </Label>
                  <p className='text-xs text-muted-foreground'>
                    {t('enrichment.classifyTypeAutoDescription')}
                  </p>
                </div>
                <Switch
                  id='classifica-tipo-automatico'
                  checked={classificaTipoAutomatico}
                  onCheckedChange={setClassificaTipoAutomatico}
                />
              </div>
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>
                <h2>{t('enrichment.emailVerification')}</h2>
              </CardTitle>
              <CardDescription>
                {t('enrichment.emailVerificationDescription')}
              </CardDescription>
            </CardHeader>
            <CardContent className='grid gap-4'>
              <div className='flex items-start justify-between gap-4'>
                <div className='grid gap-1'>
                  <Label htmlFor='proxy-email-pubblici'>
                    {t('enrichment.publicProxies')}
                  </Label>
                  <p className='text-xs text-muted-foreground'>
                    {t('enrichment.publicProxiesDescription')}
                  </p>
                </div>
                <Switch
                  id='proxy-email-pubblici'
                  checked={proxyEmailPubblici}
                  onCheckedChange={setProxyEmailPubblici}
                />
              </div>
              {proxyEmailPubblici && (
                <div className='flex items-start justify-between gap-4'>
                  <div className='grid gap-1'>
                    <Label htmlFor='numero-proxy-email'>
                      {t('enrichment.proxiesReady')}
                    </Label>
                    <p className='text-xs text-muted-foreground'>
                      {t('enrichment.proxiesReadyDescription')}
                    </p>
                  </div>
                  <Input
                    id='numero-proxy-email'
                    type='number'
                    min={1}
                    max={200}
                    className='w-24'
                    value={String(numeroProxyEmail)}
                    onChange={(e) =>
                      setNumeroProxyEmail(
                        Math.max(1, Math.min(200, Number(e.target.value) || 1))
                      )
                    }
                  />
                </div>
              )}
              <div className='flex items-start justify-between gap-4'>
                <div className='grid gap-1'>
                  <Label htmlFor='rigenera-proxy'>
                    {t('enrichment.regenerateProxies')}
                  </Label>
                  <p className='text-xs text-muted-foreground'>
                    {t('enrichment.regenerateProxiesDescription')}
                  </p>
                  {data?.proxyPool && (
                    <StatoPoolProxy
                      pool={data.proxyPool}
                      richiesti={data.numeroProxyEmail}
                    />
                  )}
                </div>
                <Button
                  id='rigenera-proxy'
                  variant='outline'
                  onClick={() => rigeneraProxy.mutate()}
                  disabled={rigeneraProxy.isPending || !!data?.proxyPool?.inCorso}
                >
                  {rigeneraProxy.isPending ? (
                    <Loader2 className='animate-spin' />
                  ) : (
                    <RefreshCw />
                  )}
                  {t('enrichment.regenerateProxiesAction')}
                </Button>
              </div>
              <div className='grid gap-3 border-t pt-4'>
                <div className='flex items-start justify-between gap-4'>
                  <div className='grid gap-1'>
                    <Label htmlFor='proxy-email-spamhaus'>
                      {t('enrichment.spamhausCheck')}
                    </Label>
                    <p className='text-xs text-muted-foreground'>
                      {t('enrichment.spamhausCheckDescription')}
                    </p>
                  </div>
                  <Switch
                    id='proxy-email-spamhaus'
                    checked={verificaProxySpamhaus}
                    disabled={!data?.spamhaus.configurato &&
                      !(spamhausChiaveModificata && spamhausChiave.trim().length > 0)}
                    onCheckedChange={setVerificaProxySpamhaus}
                  />
                </div>
                {verificaProxySpamhaus && (
                  <div className='flex items-start justify-between gap-4'>
                    <div className='grid gap-1'>
                      <Label htmlFor='minimo-proxy-spamhaus'>
                        {t('enrichment.spamhausMinimum')}
                      </Label>
                      <p className='text-xs text-muted-foreground'>
                        {t('enrichment.spamhausMinimumDescription')}
                      </p>
                    </div>
                    <Input
                      id='minimo-proxy-spamhaus'
                      type='number'
                      min={1}
                      max={200}
                      className='w-24'
                      value={String(minimoProxySpamhaus)}
                      onChange={(e) =>
                        setMinimoProxySpamhaus(
                          Math.max(1, Math.min(200, Number(e.target.value) || 1))
                        )
                      }
                    />
                  </div>
                )}
                <div className='grid gap-1'>
                  <Label htmlFor='spamhaus-chiave'>
                    {t('enrichment.spamhausKey')}
                  </Label>
                  <Input
                    id='spamhaus-chiave'
                    type='password'
                    autoComplete='new-password'
                    value={spamhausChiave}
                    placeholder={data?.spamhaus.mascherato ?? t('enrichment.spamhausKeyPlaceholder')}
                    onChange={(e) => {
                      setSpamhausChiave(e.target.value)
                      setSpamhausChiaveModificata(true)
                    }}
                  />
                  <p className='text-xs text-muted-foreground'>
                    {t('enrichment.spamhausKeyDescription')}{' '}
                    {data?.spamhaus.configurato ? `(${data.spamhaus.origine})` : ''}
                  </p>
                </div>
              </div>
              <div className='flex items-start justify-between gap-4 border-t pt-4'>
                <div className='grid gap-1'>
                  <Label htmlFor='monitor-invio-outlook-minuti'>
                    {t('enrichment.outlookDeliveryMonitorDuration')}
                  </Label>
                  <p className='text-xs text-muted-foreground'>
                    {t('enrichment.outlookDeliveryMonitorDurationDescription')}
                  </p>
                </div>
                <Input
                  id='monitor-invio-outlook-minuti'
                  type='number'
                  min={1}
                  max={1440}
                  className='w-24'
                  value={String(monitorInvioOutlookMinuti)}
                  onChange={(e) =>
                    setMonitorInvioOutlookMinuti(
                      Math.max(1, Math.min(1440, Number(e.target.value) || 1))
                    )
                  }
                />
              </div>
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>
                <h2>{t('enrichment.limits')}</h2>
              </CardTitle>
              <CardDescription>
                {t('enrichment.limitsDescription')}
              </CardDescription>
            </CardHeader>
            <CardContent className='grid gap-5'>
              {limiti && data && (
                <>
                  <div className='grid gap-2'>
                    <div className='flex flex-wrap items-center gap-2'>
                      <span className='text-sm font-medium'>
                        {t('enrichment.profiles')}
                      </span>
                      {data.profili.map((p) => {
                        const attivo =
                          limiti.workers === p.workers &&
                          limiti.smtp === p.smtp &&
                          limiti.web === p.web &&
                          limiti.llm === p.llm
                        return (
                          <Button
                            key={p.id}
                            type='button'
                            size='sm'
                            variant={attivo ? 'default' : 'outline'}
                            aria-pressed={attivo}
                            onClick={() =>
                              setLimiti({
                                ...limiti,
                                workers: p.workers,
                                smtp: p.smtp,
                                web: p.web,
                                llm: p.llm,
                              })
                            }
                          >
                            {t(`enrichment.profile.${p.id}`)}
                          </Button>
                        )
                      })}
                      <Button
                        type='button'
                        size='sm'
                        variant='ghost'
                        className='ms-auto'
                        onClick={() => setLimiti({ ...data.predefiniti })}
                      >
                        <RotateCcw />
                        {t('enrichment.restoreDefaults')}
                      </Button>
                    </div>
                    <p className='text-xs text-muted-foreground'>
                      {t('enrichment.profilesHint', { cpu: data.cpu })}
                    </p>
                  </div>
                  {(
                    [
                      [
                        'enrichment.group.parallel',
                        [
                          ['workers', 'enrichment.totalWorkers'],
                          ['smtp', 'enrichment.smtpParallel'],
                          ['web', 'enrichment.webParallel'],
                          ['llm', 'enrichment.llmParallel'],
                        ],
                      ],
                      [
                        'enrichment.group.retry',
                        [
                          ['tentativi', 'enrichment.retries'],
                          ['attesaRitentativoSecondi', 'enrichment.retryWait'],
                          ['itemBloccatoMinuti', 'enrichment.stuckAfter'],
                        ],
                      ],
                      [
                        'enrichment.group.other',
                        [
                          ['linkedInGiornaliero', 'enrichment.linkedinDaily'],
                          [
                            'linkedInRicercheGiornaliere',
                            'enrichment.linkedinSearchesDaily',
                          ],
                          [
                            'linkedInProfiliGiornalieri',
                            'enrichment.linkedinProfilesDaily',
                          ],
                          [
                            'linkedInRicercheOrarie',
                            'enrichment.linkedinSearchesHourly',
                          ],
                          [
                            'linkedInProfiliOrari',
                            'enrichment.linkedinProfilesHourly',
                          ],
                          [
                            'referentiPerAzienda',
                            'enrichment.contactsPerCompany',
                          ],
                        ],
                      ],
                    ] as const
                  ).map(([gruppo, campi]) => (
                    <fieldset key={gruppo} className='grid gap-3'>
                      <legend className='mb-1 text-sm font-medium'>
                        {t(gruppo)}
                      </legend>
                      <div className='grid grid-cols-2 gap-3'>
                        {campi.map(([k, l]) => {
                          // Sotto il limite LinkedIn si mostra quante richieste sono già partite oggi.
                          const superato =
                            k === 'linkedInGiornaliero' &&
                            data.linkedinOggi >= data.limiti.linkedInGiornaliero
                          return (
                            <div key={k} className='grid content-start gap-1.5'>
                              <Label htmlFor={`lim-${k}`}>{t(l)}</Label>
                              <Input
                                id={`lim-${k}`}
                                aria-describedby={`lim-${k}-predefinito`}
                                inputMode='numeric'
                                value={String(limiti[k])}
                                onChange={(e) =>
                                  setLimiti({
                                    ...limiti,
                                    [k]: Number(e.target.value) || 0,
                                  })
                                }
                              />
                              <p
                                id={`lim-${k}-predefinito`}
                                className='text-xs text-muted-foreground tabular-nums'
                              >
                                {t('enrichment.defaultValue', {
                                  value: data.predefiniti[k],
                                })}
                              </p>
                              {k === 'linkedInGiornaliero' && (
                                <>
                                  <p
                                    className={cn(
                                      'text-xs tabular-nums',
                                      superato
                                        ? 'font-medium text-destructive'
                                        : 'text-muted-foreground'
                                    )}
                                  >
                                    {t('enrichment.linkedinDailyToday', {
                                      count: formatNumero(data.linkedinOggi),
                                    })}
                                    {superato &&
                                      ` · ${t('enrichment.linkedinDailyLimitReached')}`}
                                  </p>
                                  {data.linkedinUso.length > 0 && (
                                    <div className='text-[11px] text-muted-foreground tabular-nums'>
                                      {data.linkedinUso.slice(0,5).map((u) => (
                                        <div key={u.utenteId} className='truncate'>
                                          {u.utenteId}: {formatNumero(u.totale)} ({t('enrichment.linkedinJob', { count: formatNumero(u.job) })} / {t('enrichment.linkedinSingolo', { count: formatNumero(u.singolo) })})
                                          {' · '}
                                          {t('enrichment.linkedinRequestsToday', {
                                            ricerche: formatNumero(u.ricerche),
                                            profili: formatNumero(u.profili),
                                            altre: formatNumero(u.altre),
                                          })}
                                          {' · '}
                                          {t('enrichment.linkedinRequestsThisHour', {
                                            ricerche: formatNumero(u.ricercheOra),
                                            profili: formatNumero(u.profiliOra),
                                          })}
                                        </div>
                                      ))}
                                    </div>
                                  )}
                                </>
                              )}
                            </div>
                          )
                        })}
                      </div>
                    </fieldset>
                  ))}
                </>
              )}
            </CardContent>
          </Card>
        </div>

        <Card>
          <CardHeader>
            <CardTitle>
              <h2>{t('enrichment.thresholds')}</h2>
            </CardTitle>
            <CardDescription>
              {t('enrichment.thresholdsDescription')}
            </CardDescription>
          </CardHeader>
          <CardContent className='grid gap-4'>
            <div className='grid gap-3 sm:grid-cols-2 lg:grid-cols-4'>
              {tipiConSoglia.map((tipo) => (
                <div key={tipo.tipo} className='grid content-start gap-1.5'>
                  <Label htmlFor={`s-${tipo.tipo}`}>{tipo.nome}</Label>
                  <Input
                    id={`s-${tipo.tipo}`}
                    aria-describedby={`s-${tipo.tipo}-aiuto`}
                    inputMode='numeric'
                    placeholder={t('enrichment.thresholdPlaceholder')}
                    value={soglie[tipo.tipo] ?? ''}
                    onChange={(e) =>
                      setSoglie({
                        ...soglie,
                        [tipo.tipo]: e.target.value
                          .replace(/\D/g, '')
                          .slice(0, 3),
                      })
                    }
                  />
                  <p
                    id={`s-${tipo.tipo}-aiuto`}
                    className='text-xs text-muted-foreground'
                  >
                    {t(
                      spiegazioniSoglia[tipo.tipo] ??
                        'enrichment.thresholdDefaultHelp'
                    )}
                  </p>
                </div>
              ))}
            </div>
            <p className='text-sm text-muted-foreground'>
              {t('enrichment.nonFieldData')}
            </p>
          </CardContent>
        </Card>
      </Main>
    </>
  )
}

export function PianificazioniPage() {
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <Pianificazioni />
      </Main>
    </>
  )
}

function Pianificazioni() {
  const { t } = useI18n()
  const me = useMe()
  const qc = useQueryClient()
  const { data: tipi = [] } = useTipi()
  const { data: vAz = [] } = useViste('Azienda')
  const { data: vCo = [] } = useViste('Contatto')
  const { data = [] } = useQuery({
    queryKey: ['admin', 'pianificazioni'],
    queryFn: async () =>
      (await api.get<Pianificazione[]>('/pianificazioni')).data,
    refetchInterval: 3000,
  })
  const [edit, setEdit] = useState<Pianificazione | 'nuova' | null>(null)
  const aggiorna = () => {
    qc.invalidateQueries({ queryKey: ['admin', 'pianificazioni'] })
    qc.invalidateQueries({ queryKey: ['jobs'] })
  }
  const avvia = useMutation({
    mutationFn: async (id: number) =>
      (await api.post<{ id: number }>(`/admin/pianificazioni/${id}/avvia`))
        .data,
    onSuccess: (job) => {
      aggiorna()
      toast.success(t('planning.started', { id: job.id }))
    },
    onError: (e) => {
      aggiorna()
      toast.error(errorMessage(e))
    },
  })
  const ferma = useMutation({
    mutationFn: async (id: number) =>
      api.post(`/admin/pianificazioni/${id}/ferma`),
    onSuccess: () => {
      aggiorna()
      toast.success(t('planning.stopped'))
    },
    onError: (e) => {
      aggiorna()
      toast.error(errorMessage(e))
    },
  })
  const elimina = useMutation({
    mutationFn: async (id: number) => api.delete(`/admin/pianificazioni/${id}`),
    onSuccess: () =>
      qc.invalidateQueries({ queryKey: ['admin', 'pianificazioni'] }),
    onError: (e) => toast.error(errorMessage(e)),
  })
  const occupato = avvia.isPending || ferma.isPending || elimina.isPending
  const apiAggiornata = data.every(
    (p) => p.jobAttivoId !== undefined && p.statoJob !== undefined
  )
  const viste = [...vAz, ...vCo]
  return (
    <>
      <PageTitle title={t('planning.title')} desc={t('planning.description')}>
        {me?.isAdmin && (
          <Button size='sm' onClick={() => setEdit('nuova')}>
            <Plus />
            {t('planning.new')}
          </Button>
        )}
      </PageTitle>
      {!apiAggiornata && (
        <p
          role='status'
          className='mb-3 text-sm text-amber-700 dark:text-amber-400'
        >
          {t('planning.apiRestart')}
        </p>
      )}
      <div className={GRIGLIA.contenitore}>
        <Table className={GRIGLIA.tabella}>
          <TableHeader className={GRIGLIA.intestazione}>
            <TableRow>
              <TableHead scope='col' className='w-[24%]'>
                {t('planning.name')}
              </TableHead>
              <TableHead scope='col' className='w-[18%]'>
                {t('planning.view')}
              </TableHead>
              <TableHead scope='col' className='w-28'>
                {t('planning.every')}
              </TableHead>
              <TableHead scope='col' className='w-36'>
                {t('planning.lastRun')}
              </TableHead>
              <TableHead scope='col' className='w-40'>
                {t('planning.status')}
              </TableHead>
              <TableHead scope='col' className='w-32'>
                <span className='sr-only'>{t('common.actions')}</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody className={GRIGLIA.corpo}>
            {data.map((p) => (
              <TableRow
                key={p.id}
                className={cn(
                  GRIGLIA.riga,
                  !p.attiva && 'text-muted-foreground'
                )}
              >
                <TableCell className={cn(GRIGLIA.cella, 'font-medium')}>
                  <div className='text-sm text-muted-foreground'>
                    {nomeTipo(tipi, p.tipo)}
                  </div>
                  <button
                    type='button'
                    className='hover:underline disabled:cursor-not-allowed disabled:no-underline disabled:opacity-70'
                    onClick={() => setEdit(p)}
                    disabled={!me?.isAdmin || p.pianificabile === false}
                    title={
                      p.pianificabile === false
                        ? t('planning.disabledDescription')
                        : undefined
                    }
                  >
                    {p.nome}
                  </button>
                  {!p.attiva && t('planning.suspended')}
                  {p.pianificabile === false && (
                    <Badge variant='outline' className='ms-2'>
                      {t('planning.disabled')}
                    </Badge>
                  )}
                </TableCell>
                <TableCell className={GRIGLIA.cella}>
                  {viste.find((v) => v.id === p.vistaId)?.nome ??
                    `#${p.vistaId}`}
                </TableCell>
                <TableCell className={GRIGLIA.cella}>
                  {t('planning.days', { count: p.frequenzaGiorni })}
                </TableCell>
                <TableCell className={cn(GRIGLIA.cella, 'tabular-nums')}>
                  {formatDataOra(p.ultimaEsecuzione) || t('planning.never')}
                </TableCell>
                <TableCell className={GRIGLIA.cella} aria-live='polite'>
                  {typeof p.jobAttivoId === 'number' && p.statoJob ? (
                    <Link
                      to='/jobs/$id'
                      params={{ id: String(p.jobAttivoId) }}
                      className='inline-flex items-center gap-1.5 hover:underline'
                    >
                      <Badge
                        variant={
                          p.statoJob === 'InCorso' ? 'default' : 'secondary'
                        }
                        className='gap-1'
                      >
                        {p.statoJob === 'InCorso' && (
                          <Loader2
                            className='size-3 animate-spin'
                            aria-hidden
                          />
                        )}
                        {t(statoPianificazione[p.statoJob])}
                      </Badge>
                      <span className='text-xs'>#{p.jobAttivoId}</span>
                    </Link>
                  ) : (
                    <span className='text-muted-foreground'>
                      {apiAggiornata
                        ? t('planning.notRunning')
                        : t('planning.unavailableStatus')}
                    </span>
                  )}
                </TableCell>
                <TableCell className={GRIGLIA.cella}>
                  <div className='flex flex-wrap gap-1 @5xl:justify-end'>
                    {!me?.isAdmin && <span className='text-xs text-muted-foreground'>Sola lettura</span>}
                    {me?.isAdmin && <>
                    <Button
                      variant='outline'
                      size='sm'
                      disabled={
                        occupato ||
                        !apiAggiornata ||
                        p.pianificabile === false ||
                        typeof p.jobAttivoId === 'number'
                      }
                      onClick={() => avvia.mutate(p.id)}
                      aria-label={`${t('planning.startNow')} ${p.nome}`}
                      title={
                        p.pianificabile === false
                          ? t('planning.disabledDescription')
                          : typeof p.jobAttivoId === 'number'
                            ? t('planning.stopCurrentFirst')
                            : undefined
                      }
                    >
                      {avvia.isPending && avvia.variables === p.id ? (
                        <Loader2 className='animate-spin' />
                      ) : (
                        <Play />
                      )}
                      {t('planning.startNow')}
                    </Button>
                    {typeof p.jobAttivoId === 'number' && (
                      <Button
                        variant='outline'
                        size='sm'
                        disabled={occupato || !apiAggiornata}
                        onClick={() => ferma.mutate(p.id)}
                        aria-label={`${t('planning.stop')} ${p.nome}`}
                      >
                        {ferma.isPending && ferma.variables === p.id ? (
                          <Loader2 className='animate-spin' />
                        ) : (
                          <Square />
                        )}
                        {t('planning.stop')}
                      </Button>
                    )}
                    <Button
                      variant='ghost'
                      size='sm'
                      disabled={
                        occupato ||
                        !apiAggiornata ||
                        typeof p.jobAttivoId === 'number'
                      }
                      onClick={() => elimina.mutate(p.id)}
                      aria-label={`${t('common.delete')} ${p.nome}`}
                    >
                      <Trash2 />
                    </Button>
                    </>}
                  </div>
                </TableCell>
              </TableRow>
            ))}
            {data.length === 0 && (
              <TableRow className={GRIGLIA.riga}>
                <TableCell
                  colSpan={6}
                  className={cn(
                    GRIGLIA.cella,
                    'text-center text-muted-foreground'
                  )}
                >
                  <CalendarClock className='me-2 inline size-4' aria-hidden />
                  {t('planning.empty')}
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </div>
      {edit && (
        <PianificazioneDialog
          p={edit === 'nuova' ? null : edit}
          onClose={() => setEdit(null)}
        />
      )}
    </>
  )
}

export function PianificazioneDialog({
  p,
  onClose,
}: {
  p: Pianificazione | null
  onClose: () => void
}) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: tipi = [] } = useTipi()
  const [nome, setNome] = useState(p?.nome ?? '')
  const [tipo, setTipo] = useState(p?.tipo ?? '')
  const [vistaId, setVistaId] = useState(p ? String(p.vistaId) : '')
  const [giorni, setGiorni] = useState(String(p?.frequenzaGiorni ?? 90))
  const [attiva, setAttiva] = useState(p?.attiva ?? true)
  const monitorConsegna = tipo === 'email.monitor-consegna-outlook'
  const { data: oggettoAttivita } = useOggettoByName(monitorConsegna ? 'attivita' : '')
  const oggettoAttivitaId = monitorConsegna ? (oggettoAttivita?.oggetto.id ?? 0) : 0
  const { data: visteAttivita = [] } = useVisteOggetto(oggettoAttivitaId)
  const tipoNonPianificabile =
    tipi.find((t) => t.tipo === tipo)?.pianificabile === false
  const tipiDisponibili = tipi.filter(
    (t) => t.pianificabile !== false || t.tipo === tipo
  )
  const entita = tipi.find((t) => t.tipo === tipo)?.entita ?? 'Azienda'
  const { data: visteStandard = [] } = useViste(entita)
  const viste = monitorConsegna ? visteAttivita : visteStandard
  const visteDisponibili = viste.filter((vista) => vista.id > 0)
  const entitaLabel = monitorConsegna
    ? t('planning.activities')
    : entita === 'Azienda'
      ? t('planning.companies')
      : t('planning.contacts')
  const m = useMutation({
    mutationFn: async () => {
      const body = {
        nome,
        tipo,
        vistaId: Number(vistaId),
        oggettoCustomId: monitorConsegna ? oggettoAttivitaId : null,
        frequenzaGiorni: Number(giorni),
        attiva,
      }
      return p
        ? api.put(`/admin/pianificazioni/${p.id}`, body)
        : api.post('/admin/pianificazioni', body)
    },
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin', 'pianificazioni'] })
      toast.success(t('planning.saved'))
      onClose()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className='sm:max-w-md'>
        <form
          className='grid gap-4'
          onSubmit={(e) => {
            e.preventDefault()
            m.mutate()
          }}
        >
          <DialogHeader>
            <DialogTitle>
              {p ? t('planning.editTitle') : t('planning.newTitle')}
            </DialogTitle>
          </DialogHeader>
          <div className='grid gap-1.5'>
            <Label htmlFor='pl-nome'>{t('planning.name')}</Label>
            <Input
              id='pl-nome'
              value={nome}
              onChange={(e) => setNome(e.target.value)}
              required
              autoFocus
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='pl-tipo'>{t('planning.enrichment')}</Label>
            <Select
              value={tipo}
              disabled={tipoNonPianificabile}
              onValueChange={(v) => {
                setTipo(v)
                setVistaId('')
              }}
            >
              <SelectTrigger id='pl-tipo' className='w-full'>
                <SelectValue placeholder={t('planning.choose')} />
              </SelectTrigger>
              <SelectContent>
                {tipiDisponibili.map((tipo) => (
                  <SelectItem key={tipo.tipo} value={tipo.tipo}>
                    {tipo.nome} ({tipo.tipo === 'email.monitor-consegna-outlook'
                      ? t('planning.activities')
                      : tipo.entita === 'Azienda'
                        ? t('planning.companies')
                        : t('planning.contacts')})
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            {tipoNonPianificabile && (
              <p className='text-xs text-amber-700 dark:text-amber-400'>
                {t('planning.disabledDescription')}
              </p>
            )}
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='pl-vista'>
              {t('planning.viewFor', {
                entity: entitaLabel,
              })}
            </Label>
            <Select value={vistaId} onValueChange={setVistaId}>
              <SelectTrigger id='pl-vista' className='w-full'>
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
          <div className='grid grid-cols-2 items-end gap-3'>
            <div className='grid gap-1.5'>
              <Label htmlFor='pl-giorni'>{t('planning.everyDays')}</Label>
              <Input
                id='pl-giorni'
                inputMode='numeric'
                value={giorni}
                onChange={(e) => setGiorni(e.target.value)}
              />
            </div>
            <label className='flex items-center gap-2 text-sm'>
              <Switch checked={attiva} onCheckedChange={setAttiva} />
              {t('planning.active')}
            </label>
          </div>
          <DialogFooter>
            <Button type='button' variant='ghost' onClick={onClose}>
              {t('planning.cancel')}
            </Button>
            <Button
              type='submit'
              disabled={
                !nome.trim() ||
                !tipo ||
                !vistaId ||
                tipoNonPianificabile ||
                m.isPending
              }
            >
              {t('planning.save')}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

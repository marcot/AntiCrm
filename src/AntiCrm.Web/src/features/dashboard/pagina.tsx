import { useState } from 'react'
import { useIsFetching, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { useTitoloPagina } from '@/hooks/use-titolo-pagina'
import {
  ArrowDown,
  ArrowLeft,
  ArrowRight,
  ArrowUp,
  Copy,
  Eye,
  Home,
  LayoutDashboard,
  Pencil,
  Pin,
  Plus,
  RefreshCw,
  Save,
  Trash2,
  Type,
  PanelTop,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe } from '@/stores/auth-store'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'
import { Switch } from '@/components/ui/switch'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Main } from '@/components/layout/main'
import { PulsanteEsporta, PulsanteImporta } from '@/components/portabilita-pulsanti'
import { ActionTooltip } from '@/components/action-tooltip'
import { PageHeader } from '@/components/layout/page-header'
import {
  MAX_PER_RIGA,
  MAX_RIGHE,
  useDashboardDati,
  useClonaDashboard,
  useDashboards,
  useHomeDashboard,
  useImpostaHome,
  widgetPredefiniti,
  type Componente,
  type DatoComponente,
} from './api'
import { EditorComponente } from './editor-componente'
import { EditorTesto } from './editor-testo'
import { ComponenteCard, ComponenteCardLive } from './grafico'
import {
  aggiungi,
  contraiDaPienoRiga,
  espandiAPienoRiga,
  puoSpostare,
  rimuovi,
  sostituisci,
  sposta,
  type Direzione,
} from './layout'

const colonneRiga: Record<number, string> = {
  1: '',
  2: 'md:grid-cols-2',
  3: 'lg:grid-cols-3',
}

/** Righe di componenti, al massimo 3 per riga: ogni riga divide la larghezza in parti uguali. */
export function GrigliaDashboard({
  dati,
  azioni,
}: {
  dati: DatoComponente[][]
  azioni?: (d: DatoComponente) => React.ReactNode
}) {
  return (
    <div className='grid gap-5'>
      {dati.map((riga, i) => (
        <div
          key={i}
          className={`grid gap-5 ${colonneRiga[riga.length] ?? 'lg:grid-cols-3'}`}
        >
          {riga.map((d, j) => (
            <ComponenteCard
              key={d.componente.id ?? j}
              dato={d}
              azioni={azioni?.(d)}
            />
          ))}
        </div>
      ))}
    </div>
  )
}

export function DashboardElencoPage() {
  const { data: elenco = [], isLoading } = useDashboards()
  const me = useMe()
  const { t } = useI18n()
  const { data: home } = useHomeDashboard()
  const imposta = useImpostaHome()
  const clona = useClonaDashboard()
  const navigate = useNavigate()
  const duplica = (id: number) =>
    clona.mutate(id, {
      onSuccess: (r) =>
        navigate({ to: '/dashboard/$id', params: { id: String(r.id) } }),
    })
  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-7 [&>*]:min-w-0'>
        <div className='flex flex-wrap items-start justify-between gap-4'>
          <div>
            <h1 className='text-[1.85rem] leading-[1.08] font-semibold tracking-[-0.035em] text-balance'>
              {t('nav.dashboard')}
            </h1>
            <p className='mt-1 max-w-2xl text-sm text-muted-foreground'>
              {t('dashboard.description')}
            </p>
          </div>
          <div className='flex flex-wrap items-center gap-2'>
            <PulsanteImporta
              url='/dashboard/importa'
              onImportato={(id) => navigate({ to: '/dashboard/$id', params: { id: String(id) } })}
            />
            <Button asChild>
              <Link to='/dashboard/$id' params={{ id: 'nuova' }}>
                <Plus />
                {t('dashboard.new')}
              </Link>
            </Button>
          </div>
        </div>

        <div className='grid gap-5 xl:grid-cols-[minmax(0,1fr)_18rem]'>
          <section className='min-w-0 overflow-hidden rounded-lg border border-border bg-card'>
            <div className='flex flex-wrap items-center justify-between gap-3 border-b border-border bg-table-header px-5 py-4'>
              <div>
                <h2 className='font-semibold'>{t('dashboard.available')}</h2>
                <p className='mt-1 text-sm text-muted-foreground'>
                  {elenco.length === 1
                    ? t('dashboard.accessibleOne')
                    : t('dashboard.accessibleMany', { count: elenco.length })}
                </p>
              </div>
            </div>

            {isLoading && (
              <div className='grid gap-0 divide-y'>
                {[1, 2].map((riga) => (
                  <div key={riga} className='grid gap-3 px-5 py-5'>
                    <Skeleton className='h-5 w-1/3' />
                    <Skeleton className='h-4 w-2/3' />
                  </div>
                ))}
              </div>
            )}

            {!isLoading && elenco.length === 0 && (
              <p className='px-5 py-10 text-sm text-muted-foreground'>
                {t('dashboard.empty')}
              </p>
            )}

            {!isLoading && elenco.length > 0 && (
              <ul className='divide-y'>
                {elenco.map((d) => (
                  <li
                    key={d.id}
                    className='flex flex-col gap-4 px-5 py-5 transition-colors hover:bg-muted/20 lg:flex-row lg:items-center lg:justify-between'
                  >
                    <div className='flex min-w-0 items-start gap-3'>
                      <span className='mt-0.5 flex size-9 shrink-0 items-center justify-center rounded-lg bg-accent text-accent-foreground'>
                        <LayoutDashboard className='size-4' aria-hidden />
                      </span>
                      <div className='min-w-0'>
                        <Link
                          to='/dashboard/$id'
                          params={{ id: String(d.id) }}
                          className='block truncate font-medium text-foreground underline-offset-4 hover:text-primary hover:underline'
                        >
                          {d.nome}
                        </Link>
                        <div className='mt-1.5 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground'>
                          {d.sistema ? (
                            <Badge variant='secondary' className='font-normal'>
                              {t('dashboard.systemReadOnly')}
                            </Badge>
                          ) : d.ownerId === me?.id ? (
                            <Badge variant='secondary' className='font-normal'>
                              {d.condivisa
                                ? t('dashboard.yoursShared')
                                : t('dashboard.yoursPrivate')}
                            </Badge>
                          ) : (
                            <Badge variant='outline' className='font-normal'>
                              {t('dashboard.sharedByOthers')}
                            </Badge>
                          )}
                          {home?.dashboard.id === d.id && (
                            <Badge variant='outline' className='font-normal'>
                              {t('dashboard.inHome')}
                            </Badge>
                          )}
                          {d.updatedAt && (
                            <span>
                              {t('dashboard.updatedOn', {
                                date: formatDataOra(d.updatedAt),
                              })}
                            </span>
                          )}
                        </div>
                      </div>
                    </div>
                    <div className='flex flex-wrap items-center gap-2 lg:shrink-0'>
                      <ActionTooltip label={`${t('dashboard.open')} ${d.nome}`}>
                        <Button variant='outline' size='icon' asChild>
                          <Link
                            to='/dashboard/$id'
                            params={{ id: String(d.id) }}
                            aria-label={`${t('dashboard.open')} ${d.nome}`}
                          >
                            <Eye />
                          </Link>
                        </Button>
                      </ActionTooltip>
                      <PulsanteEsporta url={`/dashboard/${d.id}/esporta`} soloIcona nome={d.nome} />
                      <ActionTooltip label={`${t('dashboard.duplicate')} ${d.nome}`}>
                        <Button
                          variant='ghost'
                          size='icon'
                          disabled={clona.isPending}
                          aria-label={`${t('dashboard.duplicate')} ${d.nome}`}
                          onClick={() => duplica(d.id)}
                        >
                          <Copy />
                        </Button>
                      </ActionTooltip>
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </section>

          <aside className='grid content-start gap-4'>
            <section className='rounded-lg border border-border bg-card p-4'>
              <h2 className='font-semibold'>{t('dashboard.aboutTitle')}</h2>
              <p className='mt-1 text-sm leading-6 text-muted-foreground'>
                {t('dashboard.aboutDescription')}
              </p>
              <div className='mt-4 grid gap-3 border-t border-border pt-4'>
                <div className='flex items-start gap-3'>
                  <span className='flex size-8 shrink-0 items-center justify-center rounded-md bg-accent text-accent-foreground'>
                    <Home className='size-4' aria-hidden />
                  </span>
                  <div>
                    <p className='text-sm font-medium'>
                      {t('dashboard.aboutSystem')}
                    </p>
                    <p className='mt-0.5 text-xs leading-5 text-muted-foreground'>
                      {t('dashboard.aboutSystemDescription')}
                    </p>
                  </div>
                </div>
                <div className='flex items-start gap-3'>
                  <span className='flex size-8 shrink-0 items-center justify-center rounded-md bg-accent text-accent-foreground'>
                    <Pencil className='size-4' aria-hidden />
                  </span>
                  <div>
                    <p className='text-sm font-medium'>
                      {t('dashboard.aboutOwn')}
                    </p>
                    <p className='mt-0.5 text-xs leading-5 text-muted-foreground'>
                      {t('dashboard.aboutOwnDescription')}
                    </p>
                  </div>
                </div>
              </div>
            </section>
            <div className='rounded-lg border border-primary/25 bg-accent/35 p-4'>
              <div className='flex items-start gap-3'>
                <Home
                  className='mt-0.5 size-4 shrink-0 text-primary'
                  aria-hidden
                />
                <div className='grid gap-2'>
                  <p className='text-sm leading-6 text-muted-foreground'>
                    {home && !home.predefinita ? (
                      <>
                        {t('dashboard.inHome')}:{' '}
                        <strong>{home.dashboard.nome}</strong>
                      </>
                    ) : (
                      t('dashboard.homeNote')
                    )}
                  </p>
                  {home && !home.predefinita && (
                    <Button
                      variant='outline'
                      size='sm'
                      className='w-fit'
                      disabled={imposta.isPending}
                      onClick={() => imposta.mutate({ dashboardId: null })}
                    >
                      {t('home.restoreOriginal')}
                    </Button>
                  )}
                </div>
              </div>
            </div>
          </aside>
        </div>
      </Main>
    </>
  )
}

type Bersaglio = {
  riga: number | 'nuova'
  indice: number | null
  /** Il componente da creare o modificare è un testo: si apre il suo editor. */
  testo?: boolean
} | null

export function DashboardDettaglioPage({ id }: { id: string }) {
  const { t } = useI18n()
  const nuova = id === 'nuova'
  const numero = nuova ? 0 : Number(id)
  const navigate = useNavigate()
  const qc = useQueryClient()
  const me = useMe()
  const { data, isLoading, error } = useDashboardDati(nuova ? null : numero)
  const imposta = useImpostaHome()
  const clona = useClonaDashboard()
  // Ricarica i dati della dashboard e le anteprime dei suoi componenti, senza toccare la configurazione.
  const aggiornando = useIsFetching({ queryKey: ['dashboard'] }) > 0
  const aggiorna = () => {
    void qc.invalidateQueries({ queryKey: ['dashboard', 'dati', numero] })
    void qc.invalidateQueries({ queryKey: ['dashboard', 'anteprima'] })
  }

  const [modifica, setModifica] = useState(nuova)
  const [nome, setNome] = useState('')
  const [condivisa, setCondivisa] = useState(false)
  const [righe, setRighe] = useState<Componente[][]>([])
  const [bersaglio, setBersaglio] = useState<Bersaglio>(null)
  const [elimina, setElimina] = useState(false)

  const d = data?.dashboard
  const mia = nuova || (!!d && d.ownerId === me?.id)

  const duplica = () =>
    clona.mutate(numero, {
      onSuccess: (r) =>
        navigate({ to: '/dashboard/$id', params: { id: String(r.id) } }),
    })

  const iniziaModifica = () => {
    if (!d) return
    setNome(d.nome)
    setCondivisa(d.condivisa)
    setRighe(structuredClone(d.definizione.righe))
    setModifica(true)
  }

  const salva = useMutation({
    mutationFn: async () => {
      const corpo = { nome, condivisa, definizione: { righe } }
      return (
        nuova
          ? await api.post<{ id: number }>('/dashboard', corpo)
          : await api.put<{ id: number }>(`/dashboard/${numero}`, corpo)
      ).data
    },
    onSuccess: (r) => {
      toast.success('Dashboard salvata')
      qc.invalidateQueries({ queryKey: ['dashboard'] })
      setModifica(false)
      if (nuova)
        navigate({ to: '/dashboard/$id', params: { id: String(r.id) } })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const rimuoviDashboard = useMutation({
    mutationFn: async () => api.delete(`/dashboard/${numero}`),
    onSuccess: () => {
      toast.success('Dashboard eliminata')
      qc.invalidateQueries({ queryKey: ['dashboard'] })
      navigate({ to: '/dashboard' })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  useTitoloPagina(!nuova ? d?.nome : undefined)
  if (!nuova && error) return <Errore messaggio={errorMessage(error)} />

  const sposta_ = (
    r: number,
    i: number,
    dir: Direzione,
    etichetta: string,
    icona: React.ReactNode
  ) => (
    <Tooltip>
      <TooltipTrigger asChild>
        <Button
          key={dir}
          variant='ghost'
          size='icon'
          className='size-8'
          aria-label={etichetta}
          disabled={!puoSpostare(righe, r, i, dir)}
          onClick={() => setRighe((x) => sposta(x, r, i, dir))}
        >
          {icona}
        </Button>
      </TooltipTrigger>
      <TooltipContent side='bottom'>{etichetta}</TooltipContent>
    </Tooltip>
  )

  const salvabile = nome.trim().length > 0 && righe.length > 0

  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-7 [&>*]:min-w-0'>
        <div className='flex flex-wrap items-start justify-between gap-4'>
          <div className='grid gap-2'>
            <Link
              to='/dashboard'
              className='flex w-fit items-center gap-1.5 text-sm text-muted-foreground transition-colors hover:text-foreground'
            >
              <ArrowLeft className='size-4' aria-hidden />
              {t('dashboard.all')}
            </Link>
            {modifica ? (
              <div className='grid gap-3 sm:min-w-96'>
                <div className='grid gap-1.5'>
                  <Label htmlFor='dash-nome'>{t('common.name')}</Label>
                  <Input
                    id='dash-nome'
                    value={nome}
                    onChange={(e) => setNome(e.target.value)}
                    placeholder='Es. Panoramica commerciale'
                  />
                </div>
                <div className='flex items-center gap-2'>
                  <Switch
                    id='dash-condivisa'
                    checked={condivisa}
                    onCheckedChange={setCondivisa}
                  />
                  <Label htmlFor='dash-condivisa'>
                    Condivisa con gli altri utenti (sola lettura)
                  </Label>
                </div>
              </div>
            ) : (
              <div className='flex flex-wrap items-start gap-3'>
                <span className='mt-0.5 flex size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-accent-foreground'>
                  <LayoutDashboard className='size-5' aria-hidden />
                </span>
                <div>
                  <h1 className='text-[1.85rem] leading-[1.08] font-semibold tracking-[-0.035em] text-balance'>
                    {d?.nome}
                  </h1>
                  <div className='mt-2 flex flex-wrap items-center gap-2'>
                    {d?.sistema ? (
                      <Badge variant='secondary'>
                        {t('dashboard.systemReadOnly')}
                      </Badge>
                    ) : d?.condivisa ? (
                      <Badge variant='secondary'>{t('dashboard.shared')}</Badge>
                    ) : null}
                  </div>
                </div>
              </div>
            )}
          </div>
          <div className='flex flex-wrap gap-2'>
            {modifica ? (
              <>
                <Button
                  variant='ghost'
                  onClick={() =>
                    nuova ? navigate({ to: '/dashboard' }) : setModifica(false)
                  }
                >
                  {t('common.cancel')}
                </Button>
                <Button
                  disabled={!salvabile || salva.isPending}
                  onClick={() => salva.mutate()}
                >
                  <Save />
                  {t('common.save')}
                </Button>
              </>
            ) : (
              d && (
                <>
                  <Button variant='outline' onClick={aggiorna} disabled={aggiornando}>
                    <RefreshCw className={aggiornando ? 'animate-spin' : undefined} />
                    {t('common.refresh')}
                  </Button>
                  <Button
                    variant='outline'
                    disabled={clona.isPending}
                    onClick={duplica}
                  >
                    <Copy />
                    {d.sistema
                      ? t('dashboard.duplicateToCustomize')
                      : t('dashboard.duplicate')}
                  </Button>
                  <Button
                    variant='outline'
                    disabled={imposta.isPending}
                    onClick={() =>
                      imposta.mutate({ dashboardId: d.sistema ? null : d.id })
                    }
                  >
                    <Home />
                    {t('dashboard.useAsHome')}
                  </Button>
                  {mia && (
                    <>
                      <Button variant='outline' onClick={iniziaModifica}>
                        <Pencil />
                        {t('common.edit')}
                      </Button>
                      <Button
                        variant='outline'
                        onClick={() => setElimina(true)}
                        aria-label={t('dashboard.deleteLabel')}
                      >
                        <Trash2 />
                      </Button>
                    </>
                  )}
                </>
              )
            )}
          </div>
        </div>

        {modifica ? (
          <>
            {righe.length === 0 && (
              <Card>
                <CardHeader>
                  <CardTitle className='text-base'>Dashboard vuota</CardTitle>
                  <CardDescription>
                    Aggiungi il primo componente: potrai affiancarne fino a{' '}
                    {MAX_PER_RIGA} per riga.
                  </CardDescription>
                </CardHeader>
              </Card>
            )}
            {righe.map((riga, r) => (
              <div key={r} className='grid gap-4'>
                <div
                  className={`grid gap-5 ${colonneRiga[riga.length] ?? 'lg:grid-cols-3'}`}
                >
                  {riga.map((c, i) => (
                    <ComponenteCardLive
                      key={c.id ?? `${r}-${i}`}
                      componente={c}
                      className={c.pienoRiga ? 'col-span-full' : undefined}
                      barra={
                        <div className='flex items-center'>
                          {sposta_(
                            r,
                            i,
                            'sinistra',
                            'Sposta a sinistra',
                            <ArrowLeft />
                          )}
                          {sposta_(
                            r,
                            i,
                            'destra',
                            'Sposta a destra',
                            <ArrowRight />
                          )}
                          {sposta_(
                            r,
                            i,
                            'su',
                            'Sposta nella riga sopra',
                            <ArrowUp />
                          )}
                          {sposta_(
                            r,
                            i,
                            'giu',
                            'Sposta nella riga sotto',
                            <ArrowDown />
                          )}
                          {(!c.widget || c.widget === 'testo') && (
                            <Tooltip>
                              <TooltipTrigger asChild>
                                <Button
                                  variant='ghost'
                                  size='icon'
                                  className='size-8'
                                  aria-label='Modifica componente'
                                  onClick={() =>
                                    setBersaglio({
                                      riga: r,
                                      indice: i,
                                      testo: c.widget === 'testo',
                                    })
                                  }
                                >
                                  <Pencil />
                                </Button>
                              </TooltipTrigger>
                              <TooltipContent side='bottom'>
                                Modifica componente
                              </TooltipContent>
                            </Tooltip>
                          )}
                          <Tooltip>
                            <TooltipTrigger asChild>
                              <Button
                                variant='ghost'
                                size='icon'
                                className='size-8'
                                aria-label={
                                  c.pienoRiga
                                    ? 'Riduci larghezza componente'
                                    : 'Espandi componente a tutta la riga'
                                }
                                onClick={() =>
                                  setRighe((x) =>
                                    c.pienoRiga
                                      ? contraiDaPienoRiga(x, r, i)
                                      : espandiAPienoRiga(x, r, i)
                                  )
                                }
                              >
                                <PanelTop />
                              </Button>
                            </TooltipTrigger>
                            <TooltipContent side='bottom'>
                              {c.pienoRiga
                                ? 'Riduci larghezza componente'
                                : 'Espandi componente a tutta la riga'}
                            </TooltipContent>
                          </Tooltip>
                          <Tooltip>
                            <TooltipTrigger asChild>
                              <Button
                                variant='ghost'
                                size='icon'
                                className='size-8'
                                aria-label='Rimuovi componente'
                                onClick={() =>
                                  setRighe((x) => rimuovi(x, r, i))
                                }
                              >
                                <Trash2 />
                              </Button>
                            </TooltipTrigger>
                            <TooltipContent side='bottom'>
                              Rimuovi componente
                            </TooltipContent>
                          </Tooltip>
                        </div>
                      }
                    />
                  ))}
                </div>
                {riga.length < MAX_PER_RIGA && (
                  <div>
                    <Button
                      variant='outline'
                      size='sm'
                      onClick={() => setBersaglio({ riga: r, indice: null })}
                    >
                      <Plus />
                      Aggiungi alla riga {r + 1}
                    </Button>
                    <Button
                      variant='ghost'
                      size='sm'
                      onClick={() =>
                        setBersaglio({ riga: r, indice: null, testo: true })
                      }
                    >
                      <Type />
                      Testo
                    </Button>
                  </div>
                )}
              </div>
            ))}
            <div className='flex flex-wrap items-center gap-2'>
              <Button
                variant='outline'
                disabled={righe.length >= MAX_RIGHE}
                onClick={() => setBersaglio({ riga: 'nuova', indice: null })}
              >
                <Plus />
                {righe.length === 0 ? 'Aggiungi componente' : 'Nuova riga'}
              </Button>
              <Button
                variant='outline'
                disabled={righe.length >= MAX_RIGHE}
                onClick={() =>
                  setBersaglio({ riga: 'nuova', indice: null, testo: true })
                }
              >
                <Type />
                Testo
              </Button>
              <span className='text-sm text-muted-foreground'>
                Oppure un componente predefinito:
              </span>
              {widgetPredefiniti.map((w) => (
                <Button
                  key={w.tipo}
                  variant='ghost'
                  size='sm'
                  disabled={righe.length >= MAX_RIGHE}
                  onClick={() =>
                    setRighe((x) =>
                      aggiungi(x, {
                        id: `w-${w.tipo}-${Date.now()}`,
                        titolo: w.label,
                        widget: w.tipo,
                        entita: 'Azienda',
                        filtro: { filters: [] },
                        dimensioni: [],
                        misure: [],
                        viz: 'griglia',
                      })
                    )
                  }
                >
                  <Plus />
                  {w.label}
                </Button>
              ))}
            </div>
            <EditorComponente
              aperto={bersaglio !== null && !bersaglio.testo}
              iniziale={
                bersaglio &&
                bersaglio.riga !== 'nuova' &&
                bersaglio.indice !== null
                  ? righe[bersaglio.riga][bersaglio.indice]
                  : null
              }
              onChiudi={() => setBersaglio(null)}
              onSalva={(c) => {
                if (!bersaglio) return
                setRighe((x) =>
                  bersaglio.indice !== null && bersaglio.riga !== 'nuova'
                    ? sostituisci(x, bersaglio.riga, bersaglio.indice, c)
                    : aggiungi(
                        x,
                        c,
                        bersaglio.riga === 'nuova' ? undefined : bersaglio.riga
                      )
                )
                setBersaglio(null)
              }}
            />
            <EditorTesto
              aperto={bersaglio !== null && !!bersaglio.testo}
              iniziale={
                bersaglio?.testo &&
                bersaglio.riga !== 'nuova' &&
                bersaglio.indice !== null
                  ? righe[bersaglio.riga][bersaglio.indice]
                  : null
              }
              onChiudi={() => setBersaglio(null)}
              onSalva={(c) => {
                if (!bersaglio) return
                setRighe((x) =>
                  bersaglio.indice !== null && bersaglio.riga !== 'nuova'
                    ? sostituisci(x, bersaglio.riga, bersaglio.indice, c)
                    : aggiungi(
                        x,
                        c,
                        bersaglio.riga === 'nuova' ? undefined : bersaglio.riga
                      )
                )
                setBersaglio(null)
              }}
            />
          </>
        ) : isLoading || !data ? (
          <Skeleton className='h-60 w-full' />
        ) : data.dati.length === 0 ? (
          <p className='text-sm text-muted-foreground'>
            Questa dashboard non ha ancora componenti.
          </p>
        ) : (
          <GrigliaDashboard
            dati={data.dati}
            azioni={(dato) =>
              dato.componente.id ? (
                <Button
                  variant='ghost'
                  size='icon'
                  className='size-8'
                  aria-label='Mostra solo questo componente in home'
                  title='Mostra solo questo componente in home'
                  onClick={() =>
                    imposta.mutate({
                      dashboardId: numero,
                      componenteId: dato.componente.id,
                    })
                  }
                >
                  <Pin />
                </Button>
              ) : null
            }
          />
        )}

        <ConfirmDialog
          open={elimina}
          onOpenChange={setElimina}
          title='Elimina dashboard'
          desc={`Eliminare «${d?.nome ?? ''}»? Chi la usa come home tornerà al cruscotto.`}
          confirmText='Elimina'
          destructive
          isLoading={rimuoviDashboard.isPending}
          handleConfirm={() => rimuoviDashboard.mutate()}
        />
      </Main>
    </>
  )
}

function Errore({ messaggio }: { messaggio: string }) {
  return (
    <>
      <PageHeader />
      <Main>
        <p role='alert' className='text-destructive'>
          {messaggio}
        </p>
        <Link to='/dashboard' className='text-sm text-primary hover:underline'>
          Torna alle dashboard
        </Link>
      </Main>
    </>
  )
}

/** Pagina della rotta /dashboard/$id: il parametro «nuova» apre l'editor di una dashboard vuota. */
export function DashboardDettaglioRotta() {
  const { id } = useParams({ from: '/_authenticated/dashboard/$id' })
  return <DashboardDettaglioPage key={id} id={id} />
}

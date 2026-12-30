import { useEffect, useMemo, useRef, useState } from 'react'
import { createFileRoute, Link, useNavigate } from '@tanstack/react-router'
import { AlertTriangle, CopyPlus, ExternalLink, Eye, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/layout/page-header'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { api, errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import type { ModuloWeb } from './types'
import {
  DEFAULT_CONFIG, DEFAULT_CSS, DEFAULT_HTML,
  parseConfig, renderDraftPreview, editorSnapshot,
  StatoBadge, PreviewPane,
  CodeEditor, FieldsEditor,
  type ConfigurazioneModulo, type EditorTab, type PreviewDevice,
} from './shared'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/moduli-web/$id')({
  component: ModuliWebEditPage,
})

function ModuliWebEditPage() {
  const { id } = Route.useParams()
  const moduleId = Number(id)
  const navigate = useNavigate()
  const qc = useQueryClient()

  const {
    data: versioni = [],
    isLoading,
    isError,
  } = useQuery({
    queryKey: ['admin', 'moduli-web'],
    queryFn: async () => (await api.get<ModuloWeb[]>('/admin/moduli-web')).data,
  })

  const selected = useMemo(() => versioni.find((item) => item.id === moduleId) ?? null, [versioni, moduleId])

  const [slug, setSlug] = useState('')
  const [nome, setNome] = useState('')
  const [html, setHtml] = useState(DEFAULT_HTML)
  const [css, setCss] = useState(DEFAULT_CSS)
  const [config, setConfig] = useState(DEFAULT_CONFIG)
  const [persisted, setPersisted] = useState('')
  const [tab, setTab] = useState<EditorTab>('campi')
  const [device, setDevice] = useState<PreviewDevice>('desktop')
  const [creating, setCreating] = useState(false)
  // L'ultimo modulo (o 'nuovo') già copiato negli stato dell'editor: serve a
  // ri-sincronizzare solo quando cambia la versione selezionata, non a ogni
  // refetch della query (che produrrebbe un nuovo oggetto `selected` e
  // azzererebbe tab e modifiche in lavorazione).
  const syncedId = useRef<number | 'nuovo' | null>(null)

  const currentSnapshot = editorSnapshot({ slug, nome, html, css, config })
  const dirty = persisted !== currentSnapshot
  const parsedConfig = parseConfig(config)
  const previewDocument = useMemo(
    () => renderDraftPreview(nome || 'Nuovo modulo', html, css),
    [nome, html, css]
  )

  const editable = creating || selected?.stato === 'Bozza'

  // Initialize from selected module or create new. La dipendenza `selected`
  // cambia identità a ogni refetch: il guard su syncedId evita il reset.
  useEffect(() => {
    if (isLoading || isError) return
    if (!selected) {
      if (syncedId.current === 'nuovo') return
      syncedId.current = 'nuovo'
      setCreating(true)
      setSlug('')
      setNome('')
      setHtml(DEFAULT_HTML)
      setCss(DEFAULT_CSS)
      setConfig(DEFAULT_CONFIG)
      setPersisted(editorSnapshot({ slug: '', nome: '', html: DEFAULT_HTML, css: DEFAULT_CSS, config: DEFAULT_CONFIG }))
      return
    }
    if (syncedId.current === selected.id) return
    syncedId.current = selected.id
    setCreating(false)
    setSlug(selected.slug)
    setNome(selected.nome)
    setHtml(selected.htmlTemplate)
    setCss(selected.cssTemplate)
    setConfig(selected.configurazione)
    setPersisted(editorSnapshot({ slug: selected.slug, nome: selected.nome, html: selected.htmlTemplate, css: selected.cssTemplate, config: selected.configurazione }))
    setTab('campi')
  }, [selected, isLoading, isError])

  const crea = useMutation({
    mutationFn: async (cfg: ConfigurazioneModulo) =>
      api.post<ModuloWeb>('/admin/moduli-web', {
        slug, nome, configurazione: cfg, htmlTemplate: html, cssTemplate: css,
      }),
    onSuccess: ({ data }) => {
      toast.success('Bozza creata')
      setPersisted(currentSnapshot)
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
      // Vai alla versione creata: restando su 'nuovo' il moduleId (NaN) non
      // corrisponderà mai ai dati refetchati e la pagina mostrerebbe
      // «Modulo non trovato».
      navigate({ to: '/setup/moduli-web/$id', params: { id: String(data.id) } })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  const aggiorna = useMutation({
    mutationFn: async ({ id, cfg }: { id: number; cfg: ConfigurazioneModulo }) =>
      api.put<ModuloWeb>(`/admin/moduli-web/${id}`, {
        slug, nome, configurazione: cfg, htmlTemplate: html, cssTemplate: css,
      }),
    onSuccess: () => {
      toast.success('Bozza salvata')
      setPersisted(currentSnapshot)
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  const editingAvailable = editable && !crea.isPending && !aggiorna.isPending

  const clona = useMutation({
    mutationFn: async (id: number) =>
      api.post<ModuloWeb>(`/admin/moduli-web/${id}/versione`),
    onSuccess: () => {
      toast.success('Nuova versione in bozza')
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  const pubblica = useMutation({
    mutationFn: async (id: number) =>
      api.post<ModuloWeb>(`/admin/moduli-web/${id}/pubblica`),
    onSuccess: () => {
      toast.success('Versione pubblicata')
      setPersisted(currentSnapshot)
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  const elimina = useMutation({
    mutationFn: async (id: number) => api.delete(`/admin/moduli-web/${id}`),
    onSuccess: () => {
      toast.success('Versione eliminata')
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  function updateConfig(update: (value: ConfigurazioneModulo) => void) {
    const value = parseConfig(config)
    if (!value) {
      toast.error('Correggi il JSON nella sezione Avanzate prima di modificare i campi')
      setTab('avanzate')
      return
    }
    update(value)
    setConfig(JSON.stringify(value, null, 2))
  }

  function openPreview() {
    const url = URL.createObjectURL(new Blob([previewDocument], { type: 'text/html' }))
    const previewWindow = window.open(url, '_blank')
    if (previewWindow) previewWindow.opener = null
    window.setTimeout(() => URL.revokeObjectURL(url), 30_000)
  }

  function handleSave() {
    if (!slug.trim() || !nome.trim()) {
      toast.error('Inserisci nome e slug prima di salvare')
      return
    }
    if (!parsedConfig) {
      toast.error('La configurazione JSON non è valida')
      setTab('avanzate')
      return
    }
    if (creating) crea.mutate(parsedConfig)
    else if (selected) aggiorna.mutate({ id: selected.id, cfg: parsedConfig })
  }

  function handlePublish() {
    if (!selected || selected.stato !== 'Bozza') return
    if (dirty) {
      toast.error('Salva la bozza prima di pubblicarla')
      return
    }
    const avvisi = selected.avvisiConformita ?? []
    const domanda = `Pubblicare la versione ${selected.numeroVersione} di «${selected.nome}»?`
    const conAvvisi = avvisi.length
      ? `${domanda}\n\nAvvisi sul consenso GDPR:\n- ${avvisi.join('\n- ')}\n\nPubblicare comunque?`
      : domanda
    if (window.confirm(conAvvisi)) {
      pubblica.mutate(selected.id)
    }
  }

  const statusText = dirty
    ? 'Modifiche non salvate'
    : creating ? 'Nuovo modulo non salvato'
    : selected?.stato === 'Bozza' ? 'Modifiche non pubblicate'
    : selected?.stato === 'Attiva' ? 'Versione pubblicata'
    : 'Versione archiviata'

  if (isLoading) return (
    <>
      <PageHeader />
      <Main>Caricamento…</Main>
    </>
  )

  if (isError || !selected && !creating) return (
    <>
      <PageHeader />
      <Main className='flex items-center justify-center py-12'>
        <p className='text-sm text-destructive'>Modulo non trovato.</p>
      </Main>
    </>
  )

  return (
    <>
      <PageHeader />
      <Main fixed fluid className='min-h-0 !p-0'>
        <div className='flex min-h-0 flex-1 flex-col bg-background'>
          {/* Header */}
          {selected?.avvisiConformita?.length ? (
            <div className='border-b border-border px-6 py-4'>
              <Alert>
                <AlertTriangle />
                <AlertTitle>Consenso GDPR da completare</AlertTitle>
                <AlertDescription>
                  <ul className='list-disc pl-4'>
                    {selected.avvisiConformita.map((avviso) => (
                      <li key={avviso}>{avviso}</li>
                    ))}
                  </ul>
                </AlertDescription>
              </Alert>
            </div>
          ) : null}
          <div className='border-b border-border px-6 py-4'>
            <div className='mb-3 flex items-center gap-2 text-sm text-muted-foreground'>
              <Link to='/setup/moduli-web' className='hover:text-foreground transition-colors'>
                ← Indietro ai moduli
              </Link>
            </div>
            <div className='flex flex-wrap items-center gap-2'>
              <h1 className='text-lg font-semibold tracking-tight'>{nome || 'Nuovo modulo'}</h1>
              <StatoBadge stato={creating ? 'Bozza' : (selected?.stato ?? 'Bozza')} />
            </div>
            {!editable && (
              <p className='mt-1 text-xs text-muted-foreground'>
                Questa versione è in sola lettura. Crea una nuova versione per modificarla.
              </p>
            )}
            <div className='mt-4 grid gap-4 sm:grid-cols-2'>
              <div className='grid gap-1.5'>
                <Label htmlFor='mod-nome'>Nome modulo</Label>
                <Input
                  id='mod-nome'
                  value={nome}
                  className='h-11'
                  disabled={!editingAvailable}
                  onChange={(event) => setNome(event.target.value)}
                  placeholder='Richiesta demo'
                />
              </div>
              <div className='grid gap-1.5'>
                <Label htmlFor='mod-slug'>Slug</Label>
                <Input
                  id='mod-slug'
                  value={slug}
                  className='h-11'
                  disabled={!editingAvailable}
                  onChange={(event) => setSlug(event.target.value)}
                  placeholder='richiesta-demo'
                />
              </div>
            </div>
          </div>

          {/* Tabs */}
          <div className='border-b border-border px-6'>
            <div className='flex gap-6 overflow-x-auto' role='tablist' aria-label='Configurazione modulo'>
              {(['campi', 'contenuto', 'stile', 'avanzate'] as const).map((item) => (
                <button
                  key={item}
                  type='button'
                  role='tab'
                  aria-selected={tab === item}
                  onClick={() => setTab(item)}
                  className={cn(
                    'relative py-3 text-sm font-medium text-muted-foreground capitalize outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2',
                    tab === item && 'text-primary after:absolute after:right-0 after:bottom-0 after:left-0 after:h-0.5 after:bg-primary'
                  )}
                >
                  {item}
                </button>
              ))}
            </div>
          </div>

          {/* Content + Preview */}
          <div className='grid min-h-0 flex-1 grid-cols-1 overflow-auto xl:grid-cols-[1fr_40%] xl:overflow-hidden'>
            <section className='min-w-0 overflow-y-auto p-6'>
              {tab === 'campi' && (
                <FieldsEditor config={parsedConfig} editable={editingAvailable} onUpdate={updateConfig} />
              )}
              {tab === 'contenuto' && (
                <CodeEditor label='HTML del modulo' description='Usa {{title}} e {{form.action}} come segnaposto.' value={html} onChange={setHtml} disabled={!editingAvailable} />
              )}
              {tab === 'stile' && (
                <CodeEditor label='CSS del modulo' description={'Il CSS è isolato dal resto dell\'app e deve essere autosufficiente.'} value={css} onChange={setCss} disabled={!editingAvailable} />
              )}
              {tab === 'avanzate' && (
                <div className='grid gap-8'>
                  <CodeEditor label='Configurazione JSON' description='Modifica direttamente campi, mappature, valori predefiniti e finalità.' value={config} onChange={setConfig} disabled={!editingAvailable} invalid={!parsedConfig} />
                  {selected && (
                    <div className='border-t border-border pt-6'>
                      <h3 className='text-sm font-semibold'>Gestione versione</h3>
                      <p className='mt-1 max-w-[65ch] text-sm text-muted-foreground'>
                        L'eliminazione è definitiva. Se elimini la versione attiva, la versione più recente disponibile diventa attiva.
                      </p>
                      <Button
                        variant='outline'
                        size='sm'
                        className='mt-4 text-destructive hover:text-destructive'
                        disabled={elimina.isPending}
                        onClick={() => {
                          if (window.confirm(`Eliminare la versione ${selected.numeroVersione} di «${selected.nome}»?`))
                            elimina.mutate(selected.id)
                        }}
                      >
                        <Trash2 className='mr-1.5 size-4' />
                        Elimina versione
                      </Button>
                    </div>
                  )}
                </div>
              )}
            </section>

            <PreviewPane document={previewDocument} device={device} onDeviceChange={setDevice} />
          </div>

          {/* Footer */}
          <footer className='sticky bottom-0 z-20 flex flex-wrap items-center justify-between gap-3 border-t border-border bg-background px-5 py-4'>
            <div className='flex items-center gap-2 text-sm font-medium'>
              <span className={cn(
                'size-2.5 rounded-full',
                dirty || selected?.stato === 'Bozza' || creating ? 'bg-amber-500'
                  : selected?.stato === 'Attiva' ? 'bg-emerald-500' : 'bg-muted-foreground'
              )} />
              {statusText}
            </div>
            <div className='flex flex-wrap items-center justify-end gap-2'>
              {selected?.stato === 'Attiva' && (
                <>
                  <Button variant='outline' size='sm' className='h-10' asChild>
                    <a href={`/moduli-web/${selected.slug}`} target='_blank' rel='noreferrer'>
                      <ExternalLink className='mr-1.5 size-4' />
                      Apri pubblico
                    </a>
                  </Button>
                  <Button size='sm' className='h-10' disabled={clona.isPending} onClick={() => clona.mutate(selected.id)}>
                    <CopyPlus className='mr-1.5 size-4' />
                    Nuova versione
                  </Button>
                </>
              )}
              {editable && (
                <Button
                  variant='outline'
                  size='sm'
                  className='h-10'
                  disabled={!dirty || crea.isPending || aggiorna.isPending}
                  onClick={handleSave}
                >
                  {crea.isPending || aggiorna.isPending ? 'Salvataggio…' : creating ? 'Crea bozza' : 'Salva bozza'}
                </Button>
              )}
              <Button variant='outline' size='sm' className='h-10' onClick={openPreview}>
                <Eye className='mr-1.5 size-4' />
                Prova anteprima
              </Button>
              {selected?.stato === 'Bozza' && (
                <Button size='sm' className='h-10' disabled={dirty || pubblica.isPending} onClick={handlePublish}>
                  Pubblica
                </Button>
              )}
            </div>
          </footer>
        </div>
      </Main>
    </>
  )
}

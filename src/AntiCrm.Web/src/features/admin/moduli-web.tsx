import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  ArrowDown,
  ArrowUp,
  CopyPlus,
  ExternalLink,
  Eye,
  LockKeyhole,
  Monitor,
  Plus,
  Search,
  Smartphone,
  Trash2,
} from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Textarea } from '@/components/ui/textarea'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/layout/page-header'

/* ───────── types ───────── */

type ModuloWeb = {
  id: number
  slug: string
  nome: string
  numeroVersione: number
  stato: 'Bozza' | 'Attiva' | 'Archiviata'
  configurazione: string
  htmlTemplate: string
  cssTemplate: string
  versioneInformativaId: number | null
}

/* ───────── default templates ───────── */

const DEFAULT_CONFIG = JSON.stringify(
  {
    campi: [
      { chiave: 'nome', obbligatorio: false },
      { chiave: 'email', obbligatorio: true },
      { chiave: 'telefono', obbligatorio: false },
      { chiave: 'azienda', obbligatorio: false },
    ],
    mappature: {
      nome: 'nome',
      email: 'email',
      telefono: 'telefono',
      azienda: 'azienda',
    },
    defaults: {},
    finalitaObbligatorie: [],
  },
  null,
  2
)

const DEFAULT_HTML = `<main class="mc-page">
  <section class="mc-intro" aria-labelledby="mc-title">
    <h1 id="mc-title">{{title}}</h1>
    <p>Raccontaci cosa ti serve. Ti ricontatteremo usando i recapiti che ci lasci.</p>
  </section>

  <section class="mc-panel" aria-labelledby="mc-form-title">
    <div class="mc-panel-heading">
      <h2 id="mc-form-title">I tuoi dati</h2>
      <p>I campi contrassegnati con * sono obbligatori.</p>
    </div>
    <form method="post" action="{{form.action}}" class="mc-form">
      <div class="mc-field">
        <label for="nome">Nome</label>
        <input id="nome" name="nome" type="text" autocomplete="name" />
      </div>
      <div class="mc-field">
        <label for="email">Email <span class="mc-required" aria-hidden="true">*</span></label>
        <input id="email" name="email" type="email" required autocomplete="email" aria-required="true" />
      </div>
      <div class="mc-field">
        <label for="telefono">Telefono</label>
        <input id="telefono" name="telefono" type="tel" autocomplete="tel" />
      </div>
      <div class="mc-field">
        <label for="azienda">Azienda</label>
        <input id="azienda" name="azienda" type="text" autocomplete="organization" />
      </div>
      <button type="submit">Invia la richiesta</button>
    </form>
  </section>
</main>`

const DEFAULT_CSS = `/* Template autosufficiente: non richiede il CSS del sito che lo ospita. */
:root {
  color-scheme: light;
  --mc-ink: #172a31;
  --mc-muted: #53666d;
  --mc-paper: #ffffff;
  --mc-field: #f3f7f7;
  --mc-rule: #cbd7d9;
  --mc-accent: #176b72;
  --mc-accent-dark: #10535a;
  --mc-danger: #b42318;
  font-family: "IBM Plex Sans", "Segoe UI", sans-serif;
}

* { box-sizing: border-box; }

html { min-width: 320px; background: var(--mc-field); }

body {
  min-height: 100vh;
  margin: 0;
  color: var(--mc-ink);
  background: var(--mc-field);
  font-size: 1rem;
  line-height: 1.55;
}

::selection { color: var(--mc-paper); background: var(--mc-accent); }

.mc-page {
  width: min(100% - 2rem, 70rem);
  min-height: 100vh;
  margin-inline: auto;
  padding-block: clamp(3rem, 10vw, 8rem);
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(20rem, 28rem);
  align-items: center;
  gap: clamp(3rem, 8vw, 8rem);
}

.mc-intro { max-width: 38rem; }

.mc-intro h1 {
  max-width: 24ch;
  margin: 0 0 1.5rem;
  font-size: clamp(1.75rem, 4vw, 3.25rem);
  font-weight: 600;
  letter-spacing: -0.04em;
  line-height: 0.98;
  text-wrap: balance;
}

.mc-intro p {
  max-width: 34rem;
  margin: 0;
  color: var(--mc-muted);
  font-size: clamp(1.05rem, 2vw, 1.25rem);
}

.mc-panel {
  overflow: hidden;
  border: 1px solid var(--mc-rule);
  border-radius: 0.65rem;
  background: var(--mc-paper);
}

.mc-panel-heading {
  padding: 1rem 1.25rem 0.875rem;
  border-bottom: 1px solid var(--mc-rule);
}

.mc-panel-heading h2 {
  margin: 0 0 0.25rem;
  color: var(--mc-ink);
  font-size: 1.35rem;
  line-height: 1.3;
}

.mc-panel-heading p {
  margin: 0;
  color: var(--mc-muted);
  font-size: 0.825rem;
}

.mc-form {
  padding: 1.25rem;
  display: grid;
  gap: 0.75rem;
}

.mc-field { display: grid; gap: 0.25rem; }

.mc-field label {
  font-size: 0.825rem;
  font-weight: 600;
}

.mc-field input,
.mc-field textarea {
  width: 100%;
  min-height: 2.5rem;
  padding: 0.5rem 0.75rem;
  border: 1px solid var(--mc-rule);
  border-radius: 0.4rem;
  outline: none;
  background: var(--mc-paper);
  color: var(--mc-ink);
  font: inherit;
  transition: border-color 120ms ease-out, box-shadow 120ms ease-out;
}

.mc-field textarea { min-height: 7rem; resize: vertical; }

.mc-field input:focus-visible,
.mc-field textarea:focus-visible {
  border-color: var(--mc-accent);
  box-shadow: 0 0 0 3px rgb(23 107 114 / 18%);
}

.mc-field input:user-invalid,
.mc-field textarea:user-invalid { border-color: var(--mc-danger); }

.mc-required { color: var(--mc-danger); }

.mc-form button {
  min-height: 2.75rem;
  margin-top: 0.25rem;
  padding: 0.7rem 1.25rem;
  border: 1px solid var(--mc-accent-dark);
  border-radius: 0.4rem;
  background: var(--mc-accent);
  color: var(--mc-paper);
  font: inherit;
  font-weight: 600;
  cursor: pointer;
  box-shadow: 0 1px 1px rgb(16 83 90 / 24%);
  transition: background-color 120ms ease-out, transform 120ms ease-out, box-shadow 120ms ease-out;
}

.mc-form button:hover { background: var(--mc-accent-dark); }

.mc-form button:focus-visible {
  outline: 3px solid rgb(23 107 114 / 24%);
  outline-offset: 2px;
}

.mc-form button:active { transform: translateY(1px); box-shadow: none; }
.mc-form button:disabled { opacity: 0.55; cursor: not-allowed; }

@media (max-width: 760px) {
  .mc-page {
    width: min(100% - 1.5rem, 34rem);
    padding-block: 3.5rem;
    grid-template-columns: 1fr;
    align-content: center;
    gap: 2.25rem;
  }

  .mc-intro h1 { font-size: clamp(1.75rem, 7vw, 2.5rem); }
}

@media (prefers-reduced-motion: reduce) {
  *, *::before, *::after { scroll-behavior: auto !important; transition: none !important; }
}`

type CampoModulo = { chiave: string; obbligatorio: boolean }
type ConfigurazioneModulo = {
  campi: CampoModulo[]
  mappature: Record<string, string>
  defaults: Record<string, string | null>
  finalitaObbligatorie: string[]
}
type EditorTab = 'campi' | 'contenuto' | 'stile' | 'avanzate'
type PreviewDevice = 'desktop' | 'mobile'
type MobileWorkspaceView = 'editor' | 'preview'

const DESTINAZIONI = ['nome', 'cognome', 'email', 'telefono', 'azienda']

export function ModuliWebAdminPage() {
  return (
    <>
      <PageHeader />
      <Main fixed fluid className='min-h-0 !p-0'>
        <ModuliWebWorkspace />
      </Main>
    </>
  )
}

function StatoBadge({ stato }: { stato: ModuloWeb['stato'] }) {
  return (
    <span
      className={cn(
        'inline-flex items-center rounded-sm border px-1.5 py-px text-[0.7rem] font-semibold',
        stato === 'Attiva' &&
          'border-emerald-400/60 bg-emerald-50 text-emerald-700 dark:border-emerald-600/60 dark:bg-emerald-950/40 dark:text-emerald-300',
        stato === 'Bozza' &&
          'border-amber-400/60 bg-amber-50 text-amber-800 dark:border-amber-600/60 dark:bg-amber-950/40 dark:text-amber-300',
        stato === 'Archiviata' && 'border-border bg-muted text-muted-foreground'
      )}
    >
      {stato}
    </span>
  )
}

function ModuliWebWorkspace() {
  const qc = useQueryClient()
  const {
    data: versioni = [],
    isLoading,
    isError,
  } = useQuery({
    queryKey: ['admin', 'moduli-web'],
    queryFn: async () => (await api.get<ModuloWeb[]>('/admin/moduli-web')).data,
  })

  const [selectedId, setSelectedId] = useState<number | null>(null)
  const [creating, setCreating] = useState(false)
  const [search, setSearch] = useState('')
  const [tab, setTab] = useState<EditorTab>('campi')
  const [device, setDevice] = useState<PreviewDevice>('desktop')
  const [mobileView, setMobileView] = useState<MobileWorkspaceView>('editor')
  const [slug, setSlug] = useState('')
  const [nome, setNome] = useState('')
  const [html, setHtml] = useState(DEFAULT_HTML)
  const [css, setCss] = useState(DEFAULT_CSS)
  const [config, setConfig] = useState(DEFAULT_CONFIG)
  const [persisted, setPersisted] = useState('')

  const ordered = useMemo(() => versionsToGroups(versioni), [versioni])
  const selected = versioni.find((item) => item.id === selectedId) ?? null
  const editable = creating || selected?.stato === 'Bozza'
  const currentSnapshot = editorSnapshot({ slug, nome, html, css, config })
  const dirty = persisted !== currentSnapshot
  const parsedConfig = parseConfig(config)
  const previewDocument = useMemo(
    () => renderDraftPreview(nome || 'Nuovo modulo', html, css),
    [nome, html, css]
  )

  const visibleVersions = ordered.filter((item) => {
    const query = search.trim().toLocaleLowerCase('it')
    return (
      !query ||
      `${item.nome} ${item.slug}`.toLocaleLowerCase('it').includes(query)
    )
  })

  useEffect(() => {
    if (creating || selectedId !== null || isLoading || isError) return
    if (ordered.length === 0) {
      const initial = {
        slug: '',
        nome: '',
        html: DEFAULT_HTML,
        css: DEFAULT_CSS,
        config: DEFAULT_CONFIG,
      }
      setCreating(true)
      setSlug(initial.slug)
      setNome(initial.nome)
      setHtml(initial.html)
      setCss(initial.css)
      setConfig(initial.config)
      setPersisted(editorSnapshot(initial))
      return
    }
    const preferred =
      ordered.find((item) => item.stato === 'Bozza') ?? ordered[0]
    setSelectedId(preferred.id)
  }, [creating, isError, isLoading, ordered, selectedId])

  useEffect(() => {
    if (!selected || creating) return
    setSlug(selected.slug)
    setNome(selected.nome)
    setHtml(selected.htmlTemplate)
    setCss(selected.cssTemplate)
    setConfig(selected.configurazione)
    setPersisted(
      editorSnapshot({
        slug: selected.slug,
        nome: selected.nome,
        html: selected.htmlTemplate,
        css: selected.cssTemplate,
        config: selected.configurazione,
      })
    )
    setTab('campi')
  }, [creating, selected?.id])

  const crea = useMutation({
    mutationFn: async (cfg: ConfigurazioneModulo) =>
      api.post<ModuloWeb>('/admin/moduli-web', {
        slug,
        nome,
        configurazione: cfg,
        htmlTemplate: html,
        cssTemplate: css,
      }),
    onSuccess: ({ data }) => {
      toast.success('Bozza creata')
      setCreating(false)
      setSelectedId(data.id)
      setPersisted(currentSnapshot)
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  const aggiorna = useMutation({
    mutationFn: async ({
      id,
      cfg,
    }: {
      id: number
      cfg: ConfigurazioneModulo
    }) =>
      api.put<ModuloWeb>(`/admin/moduli-web/${id}`, {
        slug,
        nome,
        configurazione: cfg,
        htmlTemplate: html,
        cssTemplate: css,
      }),
    onSuccess: () => {
      toast.success('Bozza salvata')
      setPersisted(currentSnapshot)
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  const clona = useMutation({
    mutationFn: async (id: number) =>
      api.post<ModuloWeb>(`/admin/moduli-web/${id}/versione`),
    onSuccess: ({ data }) => {
      toast.success('Nuova versione in bozza')
      setCreating(false)
      setSelectedId(data.id)
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  const pubblica = useMutation({
    mutationFn: async (id: number) =>
      api.post<ModuloWeb>(`/admin/moduli-web/${id}/pubblica`),
    onSuccess: ({ data }) => {
      toast.success('Versione pubblicata')
      setSelectedId(data.id)
      setPersisted(currentSnapshot)
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  const elimina = useMutation({
    mutationFn: async (id: number) => api.delete(`/admin/moduli-web/${id}`),
    onSuccess: () => {
      toast.success('Versione eliminata')
      setSelectedId(null)
      setPersisted('')
      qc.invalidateQueries({ queryKey: ['admin', 'moduli-web'] })
    },
    onError: (error) => toast.error(errorMessage(error)),
  })

  function selectModule(module: ModuloWeb) {
    if (dirty && !window.confirm('Scartare le modifiche non salvate?')) return
    setCreating(false)
    setSelectedId(module.id)
  }

  function startNew() {
    if (dirty && !window.confirm('Scartare le modifiche non salvate?')) return
    const next = {
      slug: '',
      nome: '',
      html: DEFAULT_HTML,
      css: DEFAULT_CSS,
      config: DEFAULT_CONFIG,
    }
    setSelectedId(null)
    setCreating(true)
    setSlug(next.slug)
    setNome(next.nome)
    setHtml(next.html)
    setCss(next.css)
    setConfig(next.config)
    setPersisted(editorSnapshot(next))
    setTab('campi')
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

  function updateConfig(update: (value: ConfigurazioneModulo) => void) {
    const value = parseConfig(config)
    if (!value) {
      toast.error(
        'Correggi il JSON nella sezione Avanzate prima di modificare i campi'
      )
      setTab('avanzate')
      return
    }
    update(value)
    setConfig(JSON.stringify(value, null, 2))
  }

  function openPreview() {
    const url = URL.createObjectURL(
      new Blob([previewDocument], { type: 'text/html' })
    )
    const previewWindow = window.open(url, '_blank')
    if (previewWindow) previewWindow.opener = null
    window.setTimeout(() => URL.revokeObjectURL(url), 30_000)
  }

  function handlePublish() {
    if (!selected || selected.stato !== 'Bozza') return
    if (dirty) {
      toast.error('Salva la bozza prima di pubblicarla')
      return
    }
    if (
      window.confirm(
        `Pubblicare la versione ${selected.numeroVersione} di «${selected.nome}»?`
      )
    ) {
      pubblica.mutate(selected.id)
    }
  }

  const statusText = dirty
    ? 'Modifiche non salvate'
    : creating
      ? 'Nuovo modulo non salvato'
      : selected?.stato === 'Bozza'
        ? 'Modifiche non pubblicate'
        : selected?.stato === 'Attiva'
          ? 'Versione pubblicata'
          : 'Versione archiviata'
  const editingAvailable = editable && !crea.isPending && !aggiorna.isPending

  return (
    <div className='flex min-h-0 flex-1 flex-col bg-background'>
      <div
        className='flex items-center gap-2 border-b border-border bg-card px-4 py-2 xl:hidden'
        aria-label='Vista workspace'
      >
        <Button
          type='button'
          size='sm'
          variant={mobileView === 'editor' ? 'secondary' : 'ghost'}
          aria-pressed={mobileView === 'editor'}
          onClick={() => setMobileView('editor')}
        >
          Editor
        </Button>
        <Button
          type='button'
          size='sm'
          variant={mobileView === 'preview' ? 'secondary' : 'ghost'}
          aria-pressed={mobileView === 'preview'}
          onClick={() => setMobileView('preview')}
        >
          <Eye className='mr-1.5 size-4' />
          Anteprima
        </Button>
      </div>
      <div className='grid min-h-0 flex-1 grid-cols-1 overflow-auto xl:grid-cols-[20.5%_39.5%_40%] xl:overflow-hidden'>
        <aside
          className={cn(
            'border-b border-border bg-card xl:min-h-0 xl:overflow-y-auto xl:border-r xl:border-b-0',
            mobileView === 'preview' && 'hidden xl:block'
          )}
        >
          <div className='border-b border-border px-5 py-5'>
            <div className='flex items-start justify-between gap-3'>
              <div>
                <h1 className='text-lg font-semibold tracking-tight'>
                  Moduli web
                </h1>
                <p className='mt-1 text-xs text-muted-foreground'>
                  {versioni.length}{' '}
                  {versioni.length === 1 ? 'versione' : 'versioni'}
                </p>
              </div>
            </div>
            <div className='relative mt-5'>
              <Search className='pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground' />
              <Input
                value={search}
                onChange={(event) => setSearch(event.target.value)}
                placeholder='Cerca modulo'
                className='h-11 pl-9'
                aria-label='Cerca modulo'
              />
            </div>
            <Button className='mt-3 h-11 w-full' onClick={startNew}>
              Nuovo modulo
            </Button>
          </div>

          <div
            className='divide-y divide-border'
            aria-label='Versioni dei moduli'
          >
            {isLoading && (
              <p className='px-5 py-6 text-sm text-muted-foreground'>
                Caricamento moduli…
              </p>
            )}
            {isError && (
              <p className='px-5 py-6 text-sm text-destructive'>
                Impossibile caricare i moduli. Riprova.
              </p>
            )}
            {!isLoading && !isError && visibleVersions.length === 0 && (
              <div className='px-5 py-8 text-sm text-muted-foreground'>
                {versioni.length === 0
                  ? 'Crea il primo modulo per iniziare.'
                  : 'Nessun modulo corrisponde alla ricerca.'}
              </div>
            )}
            {visibleVersions.map((module) => (
              <button
                key={module.id}
                type='button'
                onClick={() => selectModule(module)}
                className={cn(
                  'relative grid w-full gap-1 px-5 py-4 text-left transition-colors hover:bg-muted/60 focus-visible:z-10 focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none focus-visible:ring-inset',
                  !creating &&
                    selectedId === module.id &&
                    'bg-accent/70 before:absolute before:inset-y-0 before:left-0 before:w-px before:bg-primary'
                )}
              >
                <span className='flex items-start justify-between gap-2'>
                  <span className='min-w-0 truncate text-sm font-semibold'>
                    {module.nome}
                  </span>
                  <StatoBadge stato={module.stato} />
                </span>
                <span className='truncate text-xs text-muted-foreground'>
                  {module.slug}
                </span>
                <span className='text-xs text-muted-foreground'>
                  Versione {module.numeroVersione}
                </span>
              </button>
            ))}
          </div>
        </aside>

        <section
          className={cn(
            'min-w-0 border-b border-border bg-background xl:min-h-0 xl:overflow-y-auto xl:border-b-0',
            mobileView === 'preview' && 'hidden xl:block'
          )}
        >
          <div className='border-b border-border px-6 py-5'>
            <div className='flex flex-wrap items-center gap-2'>
              <h2 className='text-lg font-semibold tracking-tight'>
                {nome || 'Nuovo modulo'}
              </h2>
              <StatoBadge
                stato={creating ? 'Bozza' : (selected?.stato ?? 'Bozza')}
              />
            </div>
            {!editable && (
              <p className='mt-2 text-xs text-muted-foreground'>
                Questa versione è in sola lettura. Crea una nuova versione per
                modificarla.
              </p>
            )}
            <div className='mt-5 grid gap-4 sm:grid-cols-2'>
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

          <div className='border-b border-border px-6'>
            <div
              className='flex gap-6 overflow-x-auto'
              role='tablist'
              aria-label='Configurazione modulo'
            >
              {(['campi', 'contenuto', 'stile', 'avanzate'] as const).map(
                (item) => (
                  <button
                    key={item}
                    type='button'
                    role='tab'
                    aria-selected={tab === item}
                    onClick={() => setTab(item)}
                    className={cn(
                      'relative py-3 text-sm font-medium text-muted-foreground capitalize outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2',
                      tab === item &&
                        'text-primary after:absolute after:right-0 after:bottom-0 after:left-0 after:h-0.5 after:bg-primary'
                    )}
                  >
                    {item}
                  </button>
                )
              )}
            </div>
          </div>

          <div className='px-6 py-6'>
            {tab === 'campi' && (
              <FieldsEditor
                config={parsedConfig}
                editable={editingAvailable}
                onUpdate={updateConfig}
              />
            )}
            {tab === 'contenuto' && (
              <CodeEditor
                label='HTML del modulo'
                description='Usa {{title}} e {{form.action}} come segnaposto.'
                value={html}
                onChange={setHtml}
                disabled={!editingAvailable}
              />
            )}
            {tab === 'stile' && (
              <CodeEditor
                label='CSS del modulo'
                description='Il CSS è isolato dal resto dell’app e deve essere autosufficiente.'
                value={css}
                onChange={setCss}
                disabled={!editingAvailable}
              />
            )}
            {tab === 'avanzate' && (
              <div className='grid gap-8'>
                <CodeEditor
                  label='Configurazione JSON'
                  description='Modifica direttamente campi, mappature, valori predefiniti e finalità.'
                  value={config}
                  onChange={setConfig}
                  disabled={!editingAvailable}
                  invalid={!parsedConfig}
                />
                {selected && (
                  <div className='border-t border-border pt-6'>
                    <h3 className='text-sm font-semibold'>Gestione versione</h3>
                    <p className='mt-1 max-w-[65ch] text-sm text-muted-foreground'>
                      L’eliminazione è definitiva. Se elimini la versione
                      attiva, la versione più recente disponibile diventa
                      attiva.
                    </p>
                    <Button
                      variant='outline'
                      size='sm'
                      className='mt-4 text-destructive hover:text-destructive'
                      disabled={elimina.isPending}
                      onClick={() => {
                        if (
                          window.confirm(
                            `Eliminare la versione ${selected.numeroVersione} di «${selected.nome}»?`
                          )
                        )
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
          </div>
        </section>

        <PreviewPane
          document={previewDocument}
          device={device}
          onDeviceChange={setDevice}
          className={cn(mobileView === 'editor' && 'hidden xl:block')}
        />
      </div>

      <footer className='sticky bottom-0 z-20 flex flex-wrap items-center justify-between gap-3 border-t border-border bg-background px-5 py-4'>
        <div className='flex items-center gap-2 text-sm font-medium'>
          <span
            className={cn(
              'size-2.5 rounded-full',
              dirty || selected?.stato === 'Bozza' || creating
                ? 'bg-amber-500'
                : selected?.stato === 'Attiva'
                  ? 'bg-emerald-500'
                  : 'bg-muted-foreground'
            )}
          />
          {statusText}
        </div>
        <div className='flex flex-wrap items-center justify-end gap-2'>
          {selected?.stato === 'Attiva' && (
            <>
              <Button variant='outline' size='sm' className='h-10' asChild>
                <a
                  href={`/moduli-web/${selected.slug}`}
                  target='_blank'
                  rel='noreferrer'
                >
                  <ExternalLink className='mr-1.5 size-4' />
                  Apri pubblico
                </a>
              </Button>
              <Button
                size='sm'
                className='h-10'
                disabled={clona.isPending}
                onClick={() => clona.mutate(selected.id)}
              >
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
              {crea.isPending || aggiorna.isPending
                ? 'Salvataggio…'
                : creating
                  ? 'Crea bozza'
                  : 'Salva bozza'}
            </Button>
          )}
          <Button
            variant='outline'
            size='sm'
            className='h-10'
            onClick={openPreview}
          >
            <Eye className='mr-1.5 size-4' />
            Prova anteprima
          </Button>
          {selected?.stato === 'Bozza' && (
            <Button
              size='sm'
              className='h-10'
              disabled={dirty || pubblica.isPending}
              onClick={handlePublish}
            >
              Pubblica
            </Button>
          )}
        </div>
      </footer>
    </div>
  )
}

function FieldsEditor({
  config,
  editable,
  onUpdate,
}: {
  config: ConfigurazioneModulo | null
  editable: boolean
  onUpdate: (update: (value: ConfigurazioneModulo) => void) => void
}) {
  if (!config) {
    return (
      <p className='text-sm text-destructive'>
        La configurazione JSON non è valida. Correggila nella sezione Avanzate.
      </p>
    )
  }

  function move(index: number, direction: -1 | 1) {
    onUpdate((value) => {
      const target = index + direction
      if (target < 0 || target >= value.campi.length) return
      ;[value.campi[index], value.campi[target]] = [
        value.campi[target],
        value.campi[index],
      ]
    })
  }

  return (
    <div className='grid gap-8'>
      <div>
        <h3 className='text-base font-semibold'>Campi del modulo</h3>
        <div className='mt-3 overflow-hidden rounded-lg border border-border bg-card'>
          {config.campi.map((campo, index) => (
            <div
              key={`${campo.chiave}-${index}`}
              className='grid gap-3 border-b border-border px-4 py-[15px] last:border-b-0 sm:grid-cols-[minmax(0,1fr)_auto_auto] sm:items-center'
            >
              <div className='min-w-0'>
                <p className='truncate text-sm font-semibold'>
                  {fieldLabel(campo.chiave)}
                </p>
                <p className='mt-0.5 truncate text-xs text-muted-foreground'>
                  {campo.chiave}
                </p>
              </div>
              <label className='flex items-center gap-2 text-sm'>
                <Checkbox
                  checked={campo.obbligatorio}
                  disabled={!editable}
                  onCheckedChange={(checked) =>
                    onUpdate((value) => {
                      value.campi[index].obbligatorio = checked === true
                    })
                  }
                />
                Obbligatorio
              </label>
              <div className='flex items-center justify-end gap-1'>
                <Button
                  variant='ghost'
                  size='icon'
                  className='size-8'
                  title='Sposta su'
                  disabled={!editable || index === 0}
                  onClick={() => move(index, -1)}
                >
                  <ArrowUp className='size-4' />
                </Button>
                <Button
                  variant='ghost'
                  size='icon'
                  className='size-8'
                  title='Sposta giù'
                  disabled={!editable || index === config.campi.length - 1}
                  onClick={() => move(index, 1)}
                >
                  <ArrowDown className='size-4' />
                </Button>
                <Button
                  variant='ghost'
                  size='icon'
                  className='size-8 text-destructive hover:text-destructive'
                  title='Rimuovi campo'
                  disabled={!editable}
                  onClick={() =>
                    onUpdate((value) => {
                      value.campi.splice(index, 1)
                      delete value.mappature[campo.chiave]
                    })
                  }
                >
                  <Trash2 className='size-4' />
                </Button>
              </div>
            </div>
          ))}
        </div>
        {editable && (
          <Button
            variant='outline'
            size='sm'
            className='mt-3'
            onClick={() =>
              onUpdate((value) => {
                const base = value.campi.some(
                  (campo) => campo.chiave === 'messaggio'
                )
                  ? 'campo'
                  : 'messaggio'
                let chiave = base
                let suffix = 2
                while (value.campi.some((campo) => campo.chiave === chiave))
                  chiave = `${base}${suffix++}`
                value.campi.push({ chiave, obbligatorio: false })
                value.mappature[chiave] = chiave
              })
            }
          >
            <Plus className='mr-1.5 size-4' />
            Aggiungi campo
          </Button>
        )}
      </div>

      <div>
        <h3 className='text-base font-semibold'>Mappatura dati</h3>
        <p className='mt-1 max-w-[65ch] text-sm text-muted-foreground'>
          Associa i campi del modulo ai dati del Lead salvati da AntiCrm.
        </p>
        <div className='mt-3 overflow-hidden rounded-lg border border-border'>
          <div className='grid grid-cols-2 gap-3 border-b border-border bg-table-header px-4 py-2 text-xs font-semibold'>
            <span>Campo modulo</span>
            <span>Campo Lead</span>
          </div>
          {config.campi.map((campo) => (
            <div
              key={campo.chiave}
              className='grid grid-cols-2 items-center gap-3 border-b border-border px-4 py-2.5 last:border-b-0'
            >
              <span className='truncate text-sm'>
                {fieldLabel(campo.chiave)}
              </span>
              <select
                value={config.mappature[campo.chiave] ?? campo.chiave}
                disabled={!editable}
                onChange={(event) =>
                  onUpdate((value) => {
                    value.mappature[campo.chiave] = event.target.value
                  })
                }
                className='h-9 min-w-0 rounded-md border border-input bg-background px-3 text-sm outline-none focus-visible:border-ring focus-visible:ring-2 focus-visible:ring-ring/50 disabled:opacity-50'
              >
                {[...new Set([...DESTINAZIONI, campo.chiave])].map((target) => (
                  <option key={target} value={target}>
                    {fieldLabel(target)}
                  </option>
                ))}
              </select>
            </div>
          ))}
        </div>
      </div>
    </div>
  )
}

function CodeEditor({
  label,
  description,
  value,
  onChange,
  disabled,
  invalid,
}: {
  label: string
  description: string
  value: string
  onChange: (value: string) => void
  disabled: boolean
  invalid?: boolean
}) {
  return (
    <div>
      <h3 className='text-base font-semibold'>{label}</h3>
      <p className='mt-1 max-w-[65ch] text-sm text-muted-foreground'>
        {description}
      </p>
      <Textarea
        className='mt-4 min-h-[32rem] resize-y font-mono text-xs leading-relaxed'
        value={value}
        disabled={disabled}
        aria-invalid={invalid || undefined}
        onChange={(event) => onChange(event.target.value)}
      />
      {invalid && (
        <p className='mt-2 text-sm text-destructive'>
          JSON non valido. Controlla parentesi, virgole e virgolette.
        </p>
      )}
    </div>
  )
}

function PreviewPane({
  document,
  device,
  onDeviceChange,
  className,
}: {
  document: string
  device: PreviewDevice
  onDeviceChange: (device: PreviewDevice) => void
  className?: string
}) {
  return (
    <aside
      className={cn(
        'min-w-0 bg-setup/70 xl:min-h-0 xl:overflow-y-auto xl:border-l xl:border-border',
        className
      )}
    >
      <div className='flex min-h-16 flex-wrap items-center justify-between gap-3 border-b border-border px-5 py-3'>
        <div className='flex items-center gap-2'>
          <LockKeyhole className='size-4 text-primary' />
          <div>
            <h2 className='text-sm font-semibold'>Anteprima sicura</h2>
            <p className='text-xs text-muted-foreground'>
              Nessun dato inviato · scorri il form per completare il test
            </p>
          </div>
        </div>
        <div
          className='flex items-center rounded-md border border-input bg-background p-0.5'
          aria-label='Dimensione anteprima'
        >
          <Button
            variant={device === 'desktop' ? 'secondary' : 'ghost'}
            size='icon'
            className='size-8'
            title='Desktop'
            aria-pressed={device === 'desktop'}
            onClick={() => onDeviceChange('desktop')}
          >
            <Monitor className='size-4' />
          </Button>
          <Button
            variant={device === 'mobile' ? 'secondary' : 'ghost'}
            size='icon'
            className='size-8'
            title='Mobile'
            aria-pressed={device === 'mobile'}
            onClick={() => onDeviceChange('mobile')}
          >
            <Smartphone className='size-4' />
          </Button>
        </div>
      </div>
      <div className='flex min-h-[44rem] justify-center overflow-auto p-5 xl:min-h-[calc(100%-4rem)]'>
        <iframe
          title='Anteprima del modulo web'
          srcDoc={document}
          sandbox='allow-forms'
          className={cn(
            'h-[48rem] max-h-[calc(100vh-12rem)] bg-white transition-[width] duration-200 ease-out',
            device === 'desktop'
              ? 'w-full'
              : 'w-[390px] max-w-full border border-border'
          )}
        />
      </div>
    </aside>
  )
}

function parseConfig(value: string): ConfigurazioneModulo | null {
  try {
    const parsed = JSON.parse(value) as Partial<ConfigurazioneModulo>
    if (!Array.isArray(parsed.campi)) return null
    return {
      campi: parsed.campi.map((campo) => ({
        chiave: String(campo.chiave),
        obbligatorio: campo.obbligatorio === true,
      })),
      mappature: parsed.mappature ?? {},
      defaults: parsed.defaults ?? {},
      finalitaObbligatorie: parsed.finalitaObbligatorie ?? [],
    }
  } catch {
    return null
  }
}

function renderDraftPreview(title: string, html: string, css: string) {
  const safeTitle = escapeHtml(title)
  const body = (html || '<main><h1>{{title}}</h1></main>')
    .split('{{title}}')
    .join(safeTitle)
    .split('{{form.action}}')
    .join('#anteprima')
  const safeCss = (css || DEFAULT_CSS).replace(/<\/style/gi, '')
  return `<!doctype html><html lang="it"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; form-action 'none'; base-uri 'none'"><title>Anteprima · ${safeTitle}</title><style>${safeCss}</style></head><body>${body}</body></html>`
}

function escapeHtml(value: string) {
  return value
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;')
}

function editorSnapshot(value: {
  slug: string
  nome: string
  html: string
  css: string
  config: string
}) {
  return JSON.stringify(value)
}

function fieldLabel(value: string) {
  const labels: Record<string, string> = {
    nome: 'Nome',
    cognome: 'Cognome',
    email: 'Email',
    telefono: 'Telefono',
    azienda: 'Azienda',
    messaggio: 'Messaggio',
  }
  return (
    labels[value] ?? value.charAt(0).toLocaleUpperCase('it') + value.slice(1)
  )
}

function versionsToGroups(versions: ModuloWeb[]) {
  const priority: Record<ModuloWeb['stato'], number> = {
    Bozza: 0,
    Attiva: 1,
    Archiviata: 2,
  }
  return versions
    .slice()
    .sort(
      (a, b) =>
        priority[a.stato] - priority[b.stato] ||
        a.slug.localeCompare(b.slug) ||
        b.numeroVersione - a.numeroVersione
    )
}

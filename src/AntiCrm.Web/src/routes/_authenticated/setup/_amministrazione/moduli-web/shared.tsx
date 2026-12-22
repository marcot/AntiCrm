import { LockKeyhole, Monitor, Smartphone, Trash2 } from 'lucide-react'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Textarea } from '@/components/ui/textarea'
import type { ModuloWeb } from './types'

/* ───────── default templates ───────── */

export const DEFAULT_CONFIG = JSON.stringify(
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
    finalitaFacoltative: [],
  },
  null,
  2
)

export const DEFAULT_HTML = `<main class="mc-page">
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

export const DEFAULT_CSS = `/* Template autosufficiente: non richiede il CSS del sito che lo ospita. */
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

/* ───────── types ───────── */

export type CampoModulo = { chiave: string; obbligatorio: boolean }
export type ConfigurazioneModulo = {
  campi: CampoModulo[]
  mappature: Record<string, string>
  defaults: Record<string, string | null>
  finalitaObbligatorie: string[]
  finalitaFacoltative: string[]
}
export type EditorTab = 'campi' | 'contenuto' | 'stile' | 'avanzate'
export type PreviewDevice = 'desktop' | 'mobile'

const DESTINAZIONI = ['nome', 'cognome', 'email', 'telefono', 'azienda']

/* ───────── utilities ───────── */

export function parseConfig(value: string): ConfigurazioneModulo | null {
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
      finalitaFacoltative: parsed.finalitaFacoltative ?? [],
    }
  } catch {
    return null
  }
}

export function renderDraftPreview(title: string, html: string, css: string) {
  const safeTitle = escapeHtml(title)
  const body = (html || '<main><h1>{{title}}</h1></main>')
    .split('{{title}}')
    .join(safeTitle)
    .split('{{form.action}}')
    .join('#anteprima')
  const safeCss = (css || DEFAULT_CSS).replace(/<\/style/gi, '')
  return `<!doctype html><html lang="it"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; form-action 'none'; base-uri 'none'"><title>Anteprima · ${safeTitle}</title><style>${safeCss}</style></head><body>${body}</body></html>`
}

export function escapeHtml(value: string) {
  return value
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;')
}

export function editorSnapshot(value: {
  slug: string
  nome: string
  html: string
  css: string
  config: string
}) {
  return JSON.stringify(value)
}

export function fieldLabel(value: string) {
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

export function versionsToGroups(versions: ModuloWeb[]) {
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

/* ───────── components ───────── */

export function StatoBadge({ stato }: { stato: ModuloWeb['stato'] }) {
  return (
    <span
      className={cn(
        'inline-flex items-center rounded-sm border px-1.5 py-px text-[0.7rem] font-semibold',
        stato === 'Attiva' &&
          'border-emerald-400/60 bg-emerald-50 text-emerald-700 dark:border-emerald-600/60 dark:bg-emerald-950/40 dark:text-emerald-300',
        stato === 'Bozza' &&
          'border-amber-400/60 bg-amber-50 text-amber-800 dark:border-amber-600/60 dark:bg-emerald-950/40 dark:text-amber-300',
        stato === 'Archiviata' && 'border-border bg-muted text-muted-foreground'
      )}
    >
      {stato}
    </span>
  )
}

export function PreviewPane({
  document,
  device,
  onDeviceChange,
}: {
  document: string
  device: PreviewDevice
  onDeviceChange: (device: PreviewDevice) => void
}) {
  return (
    <aside className='hidden min-w-0 bg-setup/70 xl:block xl:min-h-0 xl:overflow-y-auto xl:border-l xl:border-border'>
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
      <div className='flex min-h-0 justify-center overflow-auto p-5 xl:min-h-[calc(100%-4rem)]'>
        <iframe
          title='Anteprima del modulo web'
          srcDoc={document}
          sandbox='allow-forms'
          className='h-auto w-full bg-white transition-[max-width] duration-200 ease-out xl:max-h-[calc(100%-2rem)]'
        />
      </div>
    </aside>
  )
}

export function CodeEditor({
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

export function FieldsEditor({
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
                  <span className='size-4'>↑</span>
                </Button>
                <Button
                  variant='ghost'
                  size='icon'
                  className='size-8'
                  title='Sposta giù'
                  disabled={!editable || index === config.campi.length - 1}
                  onClick={() => move(index, 1)}
                >
                  <span className='size-4'>↓</span>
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
            <span className='mr-1.5 size-4'>+</span>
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

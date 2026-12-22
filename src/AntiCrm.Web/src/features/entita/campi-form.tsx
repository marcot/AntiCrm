import { Fragment, useMemo, useState, type ReactNode } from 'react'
import { AxiosError } from 'axios'
import { ExternalLink, Loader2 } from 'lucide-react'
import {
  errorMessage,
  fieldConflicts,
  fieldErrors,
  type RecordInConflitto,
} from '@/lib/api'
import { formatData, formatNumero } from '@/lib/format'
import { percorsoRecord } from '@/lib/record-routes'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { sfondiCampo } from '@/features/entita/catalogo'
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
import { Textarea } from '@/components/ui/textarea'
import { CopiaEmail } from '@/features/entita/copia-email'

export type CampoDef = {
  key: string
  label: string
  tipo:
    | 'Testo'
    | 'TestoLungo'
    | 'Numero'
    | 'Url'
    | 'Lista'
    | 'Data'
    | 'Booleano'
    | 'Email'
    | 'Valuta'
    | 'Percentuale'
    | 'DataOra'
    | 'Ora'
    | 'ListaMultipla'
    | 'Geolocalizzazione'
    | 'Telefono'
    | 'TestoArea'
    | 'TestoRich'
    | 'AutoNumero'
    | 'Formula'
    | 'RichText'
  opzioni?: string[]
  obbligatorio?: boolean
  descrizione?: string
  ampio?: boolean
  /** Campo calcolato in sola lettura, mostrato nella stessa sezione dei campi memorizzati. */
  solaLettura?: boolean
  /** Colore di evidenza (chiave di coloriEvidenza) per l'etichetta del campo. */
  evidenza?: string | null
}

/** Una sezione del form. `colonne` 1 mette i campi in colonna; senza indicazione (o 2) sono due colonne, come sempre. */
export type Sezione = { titolo: string; campi: CampoDef[]; colonne?: 1 | 2 }

const VUOTO = '__vuoto__'
const CARATTERI_SPECIALI_EMAIL = "!#$%&'*+/=?^_`{|}~-"

function alfanumericoAscii(value: string): boolean {
  return /^[A-Za-z0-9]$/.test(value)
}

/**
 * Formato email valido, allineato a `ValoriCampo.EmailValida`: un solo @, parti locali a punti, dominio a etichette
 * e limiti di lunghezza. Il vuoto resta valido per consentire la cancellazione del campo.
 */
export function emailValida(raw: string): boolean {
  let s = raw.trim().toLowerCase()
  if (s.startsWith('mailto:')) s = s.slice(7)
  if (s === '') return true

  if (s.length > 254) return false
  const at = s.indexOf('@')
  if (at < 1 || at > 64 || at !== s.lastIndexOf('@') || at === s.length - 1) return false

  const locale = s.slice(0, at)
  if (locale.startsWith('.') || locale.endsWith('.') || locale.includes('..')) return false
  for (const char of locale) {
    if (!alfanumericoAscii(char) && char !== '.' && !CARATTERI_SPECIALI_EMAIL.includes(char)) return false
  }

  const etichette = s.slice(at + 1).split('.')
  if (etichette.length < 2 || etichette[etichette.length - 1].length < 2) return false
  return etichette.every((etichetta) =>
    etichetta.length <= 63 &&
    alfanumericoAscii(etichetta.charAt(0)) &&
    alfanumericoAscii(etichetta.charAt(etichetta.length - 1)) &&
    [...etichetta].every((char) => alfanumericoAscii(char) || char === '-'),
  )
}

/** Indirizzo pronto per essere aperto: senza schema si antepone https://. */
function hrefUrl(v: string) {
  return /^https?:\/\//i.test(v) ? v : `https://${v}`
}

/**
 * Messaggio di validazione con il record esistente reso come link in una nuova finestra, quando l'API ha
 * segnalato un conflitto di unicità (P.IVA, email, chiave esterna o campo unico): serve a verificarlo subito.
 */
function TestoErrore({
  messaggio,
  conflitto,
}: {
  messaggio: string
  conflitto?: RecordInConflitto
}) {
  const i = conflitto?.etichetta
    ? messaggio.lastIndexOf(conflitto.etichetta)
    : -1
  if (!conflitto || i < 0) return <>{messaggio}</>
  return (
    <>
      {messaggio.slice(0, i)}
      <a
        href={percorsoRecord(conflitto.entita, conflitto.id)}
        target='_blank'
        rel='noreferrer noopener'
        title='Apri il record esistente in una nuova finestra'
        className='font-medium underline underline-offset-2 hover:no-underline'
      >
        {conflitto.etichetta}
        <ExternalLink
          className='ms-0.5 inline size-3 align-baseline'
          aria-hidden
        />
      </a>
      {messaggio.slice(i + conflitto.etichetta.length)}
    </>
  )
}

/**
 * Form a sezioni per campi core e custom. Invia solo i campi cambiati (modifica parziale, ModificaRequest).
 * Gli errori di validazione dell'API sono mostrati sotto il campo relativo.
 */
export function CampiForm({
  sezioni,
  valori,
  onSubmit,
  onCancel,
  submitLabel = 'Salva',
  idPrefix = 'campo',
  azioniInAlto = false,
  allowNoChanges = false,
  children,
}: {
  sezioni: Sezione[]
  valori: Record<string, string>
  onSubmit: (cambiati: Record<string, string | null>) => Promise<void>
  onCancel?: () => void
  submitLabel?: string
  idPrefix?: string
  /** Ripete Annulla e Salva anche in cima al form, a destra: utile nei form lunghi delle schede. */
  azioniInAlto?: boolean
  /** Consente l'invio senza modifiche rispetto ai valori iniziali (utile per Action già precompilate). */
  allowNoChanges?: boolean
  /** Contenuto operativo da mostrare nella stessa scheda, prima delle azioni finali. */
  children?: ReactNode
}) {
  const [stato, setStato] = useState<Record<string, string>>(valori)
  const [errori, setErrori] = useState<Record<string, string[]>>({})
  const [conflitti, setConflitti] = useState<Record<string, RecordInConflitto>>(
    {}
  )
  const [invio, setInvio] = useState(false)
  // La bozza riparte quando cambiano i valori di partenza: confronto durante il render, senza effetto.
  const [valoriPrecedenti, setValoriPrecedenti] = useState(valori)
  if (valoriPrecedenti !== valori) {
    setValoriPrecedenti(valori)
    setStato(valori)
  }

  const cambiati = useMemo(() => {
    const out: Record<string, string | null> = {}
    for (const s of sezioni)
      for (const c of s.campi) {
        if (c.solaLettura) continue
        const prima = valori[c.key] ?? ''
        const dopo = stato[c.key] ?? ''
        if (prima.trim() !== dopo.trim())
          out[c.key] = dopo.trim() === '' ? null : dopo.trim()
      }
    return out
  }, [sezioni, valori, stato])

  // Validazione di formato lato client dei campi Email: warning immediato vicino al campo e blocco dell'invio,
  // così non si invia (né si tenta di inserire) un'email malformata. Il backend applica la stessa regola.
  const erroriClient = useMemo(() => {
    const out: Record<string, string[]> = {}
    for (const s of sezioni)
      for (const c of s.campi)
        if (
          !c.solaLettura &&
          c.tipo === 'Email' &&
          (stato[c.key] ?? '').trim() !== '' &&
          !emailValida(stato[c.key] ?? '')
        )
          out[c.key] = ['Email non valida: usa un formato come nome@dominio.it']
    return out
  }, [sezioni, stato])
  const nonValido = Object.keys(erroriClient).length > 0

  const senzaModifiche = Object.keys(cambiati).length === 0
  const azioni = (
    <>
      {onCancel && (
        <Button type='button' variant='ghost' onClick={onCancel}>
          Annulla
        </Button>
      )}
      <Button
        type='submit'
        disabled={invio || (!allowNoChanges && senzaModifiche) || nonValido}
      >
        {invio && <Loader2 className='animate-spin' />}
        {submitLabel}
      </Button>
    </>
  )

  return (
    <form
      noValidate
      className='grid gap-6'
      onSubmit={async (e) => {
        e.preventDefault()
        if (nonValido) return // non inviare email malformate (la tastiera può inviare anche col bottone disabilitato)
        setErrori({})
        setConflitti({})
        setInvio(true)
        try {
          await onSubmit(cambiati)
        } catch (err) {
          const perCampo = fieldErrors(err)
          // Anche un 409 generico (es. vincolo DB su un record non visibile) deve restare leggibile nel form.
          setErrori(
            Object.keys(perCampo).length > 0
              ? perCampo
              : { __record: [errorMessage(err)] }
          )
          setConflitti(fieldConflicts(err))
          // Gli errori HTTP sono già stati presentati all'utente; gli errori di programmazione restano visibili in console.
          if (!(err instanceof AxiosError)) throw err
        } finally {
          setInvio(false)
        }
      }}
    >
      {azioniInAlto && <div className='flex justify-end gap-2'>{azioni}</div>}
      {(errori.__record || errori.record || errori['']) && (
        <div
          role='alert'
          className='rounded-md border border-destructive/40 bg-destructive/10 px-3 py-2 text-sm text-destructive'
        >
          {(errori.__record || errori.record || errori['']).join(' ')}
        </div>
      )}
      {sezioni.map((s, indiceSezione) => (
        <fieldset key={`${indiceSezione}-${s.titolo}`} className='grid gap-4'>
          <legend className='mb-2 text-sm font-semibold text-muted-foreground uppercase'>
            {s.titolo}
          </legend>
          <div
            className={
              s.colonne === 1 ? 'grid gap-4' : 'grid gap-4 sm:grid-cols-2'
            }
          >
            {s.campi.map((c) => {
              const id = `${idPrefix}-${c.key.replace(/\W/g, '-')}`
              const err =
                erroriClient[c.key] ??
                errori[c.key] ??
                errori[c.key.replace(/^custom\./, 'custom.')]
              const descId = err
                ? `${id}-err`
                : c.descrizione
                  ? `${id}-desc`
                  : undefined
              const v = stato[c.key] ?? ''
              const set = (x: string) => setStato((p) => ({ ...p, [c.key]: x }))
              return (
                <div
                  key={c.key}
                  className={cn(
                    'grid content-start gap-1.5',
                    c.evidenza &&
                      cn(
                        'rounded-md border p-3',
                        sfondiCampo[c.evidenza] ?? sfondiCampo.slate
                      ),
                    (c.ampio || c.tipo === 'TestoLungo') && 'sm:col-span-2'
                  )}
                >
                  <div className='flex items-center justify-between gap-2'>
                    <Label
                      htmlFor={c.solaLettura ? undefined : id}
                      id={`${id}-label`}
                    >
                      {c.label}
                      {c.obbligatorio && <span aria-hidden> *</span>}
                    </Label>
                    {c.tipo === 'Url' && v.trim() !== '' && (
                      <a
                        href={hrefUrl(v.trim())}
                        target='_blank'
                        rel='noreferrer noopener'
                        title='Apri in una nuova finestra'
                        aria-label={`Apri ${c.label} in una nuova finestra`}
                        className='shrink-0 text-muted-foreground hover:text-foreground'
                      >
                        <ExternalLink className='size-4' aria-hidden />
                      </a>
                    )}
                    {c.tipo === 'Email' && <CopiaEmail email={v} />}
                  </div>
                  {c.solaLettura ? (
                    <div
                      id={id}
                      aria-labelledby={`${id}-label`}
                      aria-describedby={descId}
                      className={cn(
                        'flex min-h-9 items-center rounded-md border border-input bg-muted/30 px-3 py-2 text-sm',
                        c.tipo === 'TestoLungo' &&
                          'break-words whitespace-pre-wrap',
                        !v && 'text-muted-foreground'
                      )}
                    >
                      {testoValore(c.tipo, v)}
                    </div>
                  ) : c.tipo === 'Booleano' ? (
                    <Switch
                      id={id}
                      checked={v === 'true'}
                      onCheckedChange={(x) => set(x ? 'true' : 'false')}
                      aria-describedby={descId}
                    />
                  ) : c.tipo === 'TestoLungo' ? (
                    <Textarea
                      id={id}
                      value={v}
                      onChange={(e) => set(e.target.value)}
                      rows={3}
                      aria-invalid={!!err}
                      aria-describedby={descId}
                    />
                  ) : c.tipo === 'Lista' ? (
                    <Select
                      value={v === '' ? VUOTO : v}
                      onValueChange={(x) => set(x === VUOTO ? '' : x)}
                    >
                      <SelectTrigger
                        id={id}
                        className='w-full'
                        aria-invalid={!!err}
                        aria-describedby={descId}
                      >
                        <SelectValue />
                      </SelectTrigger>
                      <SelectContent>
                        {!c.obbligatorio && (
                          <SelectItem value={VUOTO}>—</SelectItem>
                        )}
                        {(c.opzioni ?? []).map((o) => (
                          <SelectItem key={o} value={o}>
                            {o}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  ) : (
                    <Input
                      id={id}
                      value={v}
                      onChange={(e) => set(e.target.value)}
                      type={
                        c.tipo === 'Email'
                          ? 'email'
                          : c.tipo === 'Url'
                            ? 'url'
                            : c.tipo === 'Data' || c.tipo === 'DataOra'
                              ? 'date'
                              : 'text'
                      }
                      inputMode={
                        c.tipo === 'Numero' ||
                        c.tipo === 'Valuta' ||
                        c.tipo === 'Percentuale'
                          ? 'decimal'
                          : undefined
                      }
                      required={c.obbligatorio}
                      aria-invalid={!!err}
                      aria-describedby={descId}
                    />
                  )}
                  {err ? (
                    <p id={`${id}-err`} className='text-sm text-destructive'>
                      {err.map((m, i) => (
                        <Fragment key={i}>
                          {i > 0 && ' '}
                          <TestoErrore
                            messaggio={m}
                            conflitto={conflitti[c.key]}
                          />
                        </Fragment>
                      ))}
                    </p>
                  ) : c.descrizione ? (
                    <p
                      id={`${id}-desc`}
                      className='text-sm text-muted-foreground'
                    >
                      {c.descrizione}
                    </p>
                  ) : null}
                </div>
              )
            })}
          </div>
        </fieldset>
      ))}
      {children}
      <div className='flex justify-end gap-2'>{azioni}</div>
    </form>
  )
}

/** Un valore memorizzato come lo legge una persona: Sì/No, data italiana, numero formattato. */
export function testoValore(tipo: CampoDef['tipo'], v: unknown): string {
  if (v === null || v === undefined || v === '') return '—'
  if (tipo === 'Booleano')
    return v === true || v === 'true' || v === 1 ? 'Sì' : 'No'
  if (tipo === 'Data' || tipo === 'DataOra') return formatData(String(v))
  if (tipo === 'Numero' || tipo === 'Valuta' || tipo === 'Percentuale')
    return formatNumero(v)
  return String(v)
}

/** Valori iniziali del form a partire da campi core e custom di un dettaglio. */
export function valoriDa(
  campi: Record<string, unknown>,
  custom: Record<string, unknown>,
  extra: Record<string, string> = {}
) {
  const out: Record<string, string> = { ...extra }
  for (const [k, v] of Object.entries(campi))
    out[k] = v === null || v === undefined ? '' : String(v)
  for (const [k, v] of Object.entries(custom))
    out[`custom.${k}`] = v === null || v === undefined ? '' : String(v)
  return out
}

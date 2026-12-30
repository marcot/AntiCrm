import axios, { AxiosError } from 'axios'
import { runtimeT } from '@/i18n/runtime'

/** Client HTTP verso l'API: stessa origine, cookie di sessione e token antiforgery. */
export const api = axios.create({
  baseURL: '/api',
  withCredentials: true,
  xsrfCookieName: 'XSRF-TOKEN',
  xsrfHeaderName: 'X-XSRF-TOKEN',
})

let csrfPromise: Promise<void> | null = null

/** Ottiene (una volta) il cookie XSRF-TOKEN; va richiamato dopo login/logout perché il token cambia con l'utente. */
export function refreshCsrf(): Promise<void> {
  csrfPromise = api.get('/auth/csrf').then(() => undefined)
  return csrfPromise
}

api.interceptors.request.use(async (config) => {
  const method = (config.method ?? 'get').toLowerCase()
  if (
    !['get', 'head', 'options'].includes(method) &&
    !config.url?.endsWith('/auth/csrf')
  ) {
    await (csrfPromise ?? refreshCsrf())
  }
  return config
})

/** Messaggio leggibile da un errore dell'API ({ message, errors }). */
/** L'utente ha scelto di non procedere: nessun errore da mostrare. */
export class Annullato extends Error {}

/**
 * Una modifica che il server può fermare con 409 + `dipendenze` (campo usato da formule, viste o report):
 * mostra l'elenco, chiede conferma e la ripete con `?conferma=true`. Se l'utente rinuncia lancia Annullato.
 */
export async function conConfermaDipendenze<T>(
  chiama: (params?: { conferma: true }) => Promise<T>
): Promise<T> {
  try {
    return await chiama()
  } catch (e) {
    const data =
      e instanceof AxiosError && e.response?.status === 409
        ? (e.response.data as { message?: string; dipendenze?: string[] })
        : undefined
    if (!data?.dipendenze?.length) throw e
    if (
      !window.confirm(
        `${data.message}:\n\n• ${data.dipendenze.join('\n• ')}\n\n${runtimeT('common.proceedAnyway')}`
      )
    )
      throw new Annullato()
    return chiama({ conferma: true })
  }
}

/** Messaggio d'errore da mostrare, o null se l'utente ha solo annullato. */
export function erroreDaMostrare(error: unknown): string | null {
  return error instanceof Annullato ? null : errorMessage(error)
}

export function errorMessage(
  error: unknown,
  fallback = runtimeT('errors.generic')
): string {
  if (error instanceof AxiosError) {
    const data = error.response?.data as { message?: string } | undefined
    if (data?.message) return data.message
    if (error.response?.status === 429) return runtimeT('errors.rateLimited')
    if (!error.response) return runtimeT('errors.serverUnavailable')
  }
  return fallback
}

export function fieldErrors(error: unknown): Record<string, string[]> {
  if (error instanceof AxiosError) {
    const data = error.response?.data as
      { errors?: Record<string, string[]> } | undefined
    return data?.errors ?? {}
  }
  return {}
}

// ---- Tipi condivisi con l'API

export type Entita = 'Azienda' | 'Contatto'

/** Record esistente che ha bloccato una scrittura per unicità (P.IVA, email, chiave esterna o campo unico di un oggetto). */
export type RecordInConflitto = {
  /** «Azienda», «Contatto» oppure il Developer Name di un oggetto custom. */
  entita: string
  id: number
  etichetta: string
}

/** Per ogni errore di unicità, il record esistente da collegare, indicizzato per campo. */
export function fieldConflicts(
  error: unknown
): Record<string, RecordInConflitto> {
  if (error instanceof AxiosError) {
    const data = error.response?.data as
      { conflitti?: Record<string, RecordInConflitto> } | undefined
    return data?.conflitti ?? {}
  }
  return {}
}

export type TipoColonna =
  | 'Testo'
  | 'Email'
  | 'TestoLungo'
  | 'Numero'
  | 'Data'
  | 'Booleano'
  | 'Lista'
  | 'Utente'
  | 'Url'
  | 'Valuta'
  | 'Percentuale'
  | 'DataOra'
  | 'Ora'
  | 'ListaMultipla'
  | 'Geolocalizzazione'
  | 'Telefono'
  | 'RichText'

export type Colonna = {
  key: string
  label: string
  tipo: TipoColonna
  gruppo: string
  defaultVisibile: boolean
  opzioni: string[] | null
  operatori: string[]
  /** Campo calcolato: valore letto a ogni lettura, non modificabile. */
  calcolata?: boolean
  /** Colore con cui evidenziare i valori nelle liste; null = aspetto standard. */
  evidenza?: string | null
  /** Se presente, l'evidenza vale solo per i valori uguali a questo testo (campi calcolati). */
  evidenzaSeValore?: string | null
}

export type Filtro = {
  field: string
  op: string
  value?: unknown
  /** Dashboard filters only: how this condition combines with the previous one. */
  logic?: 'and' | 'or'
}
export type Ordinamento = { field: string; desc: boolean }

export type EntityQuery = {
  q?: string
  filters: Filtro[]
  sort: Ordinamento[]
  columns: string[]
  page: number
  pageSize: number
  ids?: number[]
  /** Vista di sistema: solo i record aperti recentemente dall'utente. */
  recenti?: boolean
}

export type Riga = Record<string, unknown> & {
  id: number
  version: number
  aziendaId?: number
}

export type QueryResult = { total: number; rows: Riga[]; columns: string[] }

export type Me = {
  id: string
  email: string
  nome: string
  ruoli: string[]
  isAdmin: boolean
  lingua: string | null
  /** Presente solo durante un'impersonazione: l'Admin originale e la scadenza assoluta. */
  impersonazione?: {
    utenteOriginale: { id: string; email: string; nome: string }
    scadeAlle: string
  } | null
}

export type Qualifica = {
  id: number
  nome: string
  colore: string
  ordine: number
  attiva: boolean
}

export type Audit = {
  createdAt: string
  createdBy: string | null
  updatedAt: string
  updatedBy: string | null
}

export type ContattoSintesi = {
  id: number
  crmKey: string
  nome: string
  cognome: string | null
  ruolo: string | null
  email: string | null
  telefono: string | null
  linkedIn: string | null
  /** Null quando il ruolo non può leggere il campo (fase 7, sicurezza di campo). */
  principale: boolean | null
  attivo: boolean | null
  esitoVerificaEmail: string | null
  statoImpiego: string | null
  version: number
  /** Categoria generale del ruolo (CEO, Vendite, IT…), in sola lettura. */
  categoriaRuolo: string | null
  /** Categoria dei Ruoli cercati (guida «Trova referenti») e sua priorità nell'ordine corrente (1 = più importante). */
  ruoloCercato: string | null
  prioritaRuolo: number | null
}

export type AziendaDettaglio = {
  id: number
  crmKey: string
  version: number
  campi: Record<string, string | number | null>
  customFields: Record<string, unknown>
  chiavi: { codice: string; nome: string; valore: string }[]
  contatti: ContattoSintesi[]
  audit: Audit
}

export type ContattoDettaglio = {
  id: number
  crmKey: string
  version: number
  azienda: {
    id: number
    crmKey: string
    ragioneSociale: string
    qualifica: string
    sito: string | null
  }
  campi: Record<string, string | number | boolean | null>
  customFields: Record<string, unknown>
  esperienze: {
    azienda: string
    aziendaLinkedInUrl: string | null
    ruolo: string | null
    inizio: string | null
    fine: string | null
    attuale: boolean
  }[]
  emailEscluse: string[]
  audit: Audit
}

export type CampoCustom = {
  id: number
  entita: Entita
  /** Developer Name: nome interno stabile del campo. */
  name: string
  etichetta: string
  tipo:
    | 'Testo'
    | 'TestoLungo'
    | 'Numero'
    | 'Url'
    | 'Lista'
    | 'Data'
    | 'Booleano'
    | 'Email'
    | 'AutoNumero'
    | 'Formula'
    | 'Valuta'
    | 'DataOra'
    | 'Geolocalizzazione'
    | 'Percentuale'
    | 'Telefono'
    | 'ListaMultipla'
    | 'TestoArea'
    | 'TestoRich'
    | 'Ora'
  /** Campo di sistema usato dagli arricchimenti: non si modifica né si elimina. */
  protetto?: boolean
  opzioni: string[] | null
  default: string | null
  codiceValuta?: string | null
  scala?: number | null
  formatoAutoNumero?: string | null
  /** Colore con cui evidenziare i valori nelle liste; null = aspetto standard. */
  colore?: string | null
  ordine: number
  visibileInLista: boolean
  attivo: boolean
}

export type TipoChiave = {
  id: number
  codice: string
  nome: string
  normalizzazione: 'Testo' | 'Url' | 'Dominio'
}

/** Campo in sola lettura il cui valore è un'espressione. */
export type CampoCalcolato = {
  id: number
  entita: Entita
  oggettoCustomId?: number | null
  /** Developer Name: nome interno stabile del campo. */
  name: string
  etichetta: string
  tipo: TipoColonna
  espressione: string
  ordine: number
  visibileInLista: boolean
  attivo: boolean
  /** Colore con cui evidenziare i valori nelle liste; null = aspetto standard. */
  colore?: string | null
  /** Se presente, il colore si applica solo ai valori uguali a questo testo. */
  coloreSeValore?: string | null
  /** Presente quando l'espressione non compila: il campo non compare in liste e filtri. */
  errore?: string | null
  riferimenti?: string[]
}

/** Valore calcolato di un record, per la scheda. */
export type ValoreCalcolato = {
  chiave: string
  etichetta: string
  tipo: TipoColonna
  /** Colore di evidenza nelle schede; null = standard. */
  evidenza?: string | null
  valore: unknown
}

export type StoricoRiga = {
  id: number
  entita: string
  entitaId: number
  operazione: 'Insert' | 'Update' | 'Delete' | 'Evento'
  campo: string
  valoreVecchio: string | null
  valoreNuovo: string | null
  utenteId: string
  data: string
  origine: 'Utente' | 'Import' | 'Arricchimento' | 'Sistema' | 'Api' | 'Azione'
  origineId: number | null
  etichetta: string | null
  livello: 'info' | 'avviso' | 'errore' | null
}

export type Vista = {
  id: number
  entita: Entita
  nome: string
  condivisa: boolean
  ownerId: string
  mia: boolean
  definizione: EntityQuery
  updatedAt: string
  sistema?: boolean
}

export const entitaPath = (e: Entita) =>
  e === 'Azienda' ? 'aziende' : 'contatti'

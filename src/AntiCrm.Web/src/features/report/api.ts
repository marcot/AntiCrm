import { useQuery } from '@tanstack/react-query'
import { api } from '@/lib/api'
import type { DefRelazione, Oggetto } from '@/features/oggetti/api'

export type Nodo = { tipo: string; oggettoId: number | null }

export type Join = {
  id: string
  da: string
  relazioneId: number | null
  core: string | null
  inversa: boolean
  opzionale: boolean
}

/** `soloData` vale solo nel raggruppamento di un campo data: raggruppa per giorno, ignorando l'orario. */
export type Field = { istanza: string; campo: string; soloData?: boolean }

/**
 * Filtro su un campo. `logica` lo lega al filtro precedente (assente = 'and'; sul primo non conta).
 * Come in SQL, E si valuta prima di O: «A E B O C» è «(A E B) O C».
 */
export type Filter = Field & {
  op: string
  valore: string
  logica?: 'and' | 'or'
}

/** Vero se almeno un filtro è legato al precedente con O. */
export const usaFiltriInOr = (filtri: readonly Filter[]) =>
  filtri.some((f, i) => i > 0 && f.logica === 'or')

/** Criterio di ordinamento in ordine di priorità: campo, o misura (indice in `misure`); `desc` sceglie la direzione. */
export type Ordine = {
  istanza?: string
  campo?: string
  /** Il server restituisce `null` (non `undefined`) per gli ordinamenti su un campo. */
  misura?: number | null
  desc: boolean
}

/** Vero se il criterio ordina su una misura: `misura` può mancare, essere `undefined` o `null`. */
export const haMisura = (o: Ordine): o is Ordine & { misura: number } =>
  o.misura !== undefined && o.misura !== null

/** Misura di un report aggregato: il campo manca solo per il conteggio di tutte le righe. */
export type Misura = {
  funzione: 'count' | 'sum' | 'avg' | 'min' | 'max' | 'contattiAzienda'
  istanza?: string
  campo?: string
}

/** Condizione su una misura (HAVING): `misura` è l'indice in `misure`, per esempio «Conteggio > 1». */
export type CondizioneMisura = {
  misura: number
  op: 'eq' | 'neq' | 'gt' | 'gte' | 'lt' | 'lte'
  valore: number
}

export type Spec = {
  radice: Nodo
  join: Join[]
  colonne: Field[]
  filtri: Filter[]
  ordinamento: Ordine[]
  raggruppamento: Field[]
  /** Ordine delle colonne mostrate nei report aggregati: gruppi e misure (misura.m0, misura.m1...). */
  ordineRisultato?: Field[]
  misure: Misura[]
  /** Assente nei report salvati prima di questa funzione. */
  condizioni?: CondizioneMisura[]
}

/** Colonne mostrate da un report: quelle scelte, oppure i campi raggruppati e le misure. */
export const numeroColonneReport = (d: Spec) =>
  d.colonne.length || d.raggruppamento.length + d.misure.length

export type ReportColumn = {
  istanza: string
  campo: string
  etichetta: string
  tipo: string
  /** Record collegato alla cella: «Azienda» per la Ragione sociale, «Contatto» per il Nome. */
  ancora?: 'Azienda' | 'Contatto' | null
  /** Chiave in `idRighe` dell'id del link, se non è l'istanza della colonna (es. il contatto principale di un'azienda). */
  chiaveAncora?: string | null
}

export type ReportResult = {
  total: number
  colonne: ReportColumn[]
  righe: (string | number | null)[][]
  /** Per ogni riga, l'id dei record Azienda e Contatto presenti, per istanza. */
  idRighe?: Record<string, number>[] | null
}

export type ReportSummary = {
  id: number
  nome: string
  condiviso: boolean
  ownerId: string
  createdAt: string | null
  updatedAt: string | null
}

export type SavedReport = ReportSummary & {
  definizione: Spec
}

export type ReportCatalog = {
  oggetti: Oggetto[]
  relazioni: DefRelazione[]
}

export const reportKey = (n: Nodo) => `${n.tipo}:${n.oggettoId ?? ''}`

export const operatorLabels: Record<string, string> = {
  eq: 'Uguale a',
  neq: 'Diverso da',
  contains: 'Contiene',
  notContains: 'Non contiene',
  startsWith: 'Inizia con',
  gt: 'Maggiore di',
  gte: 'Maggiore o uguale',
  lt: 'Minore di',
  lte: 'Minore o uguale',
  isEmpty: 'Vuoto',
  isNotEmpty: 'Non vuoto',
}

export function useReportCatalog() {
  return useQuery({
    queryKey: ['report-catalogo'],
    queryFn: async () =>
      (await api.get<ReportCatalog>('/report/catalogo')).data,
  })
}

export function useSavedReports() {
  return useQuery({
    queryKey: ['report-salvati'],
    queryFn: async () => (await api.get<ReportSummary[]>('/report')).data,
  })
}

export function useSavedReport(id: number | null) {
  return useQuery({
    queryKey: ['report', id],
    queryFn: async () => (await api.get<SavedReport>(`/report/${id}`)).data,
    enabled: id !== null && Number.isInteger(id) && id > 0,
  })
}

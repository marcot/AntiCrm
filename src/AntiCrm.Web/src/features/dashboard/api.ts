import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { api, errorMessage, type Colonna, type Filtro } from '@/lib/api'

export type Funzione = 'count' | 'sum' | 'avg' | 'min' | 'max'
export type Viz = 'griglia' | 'barre' | 'barre-stacked' | 'linee' | 'torta'

/** Componenti predefiniti (quelli della Home di sistema): dati che non sono aggregazioni. */
export const widgetPredefiniti = [
  { tipo: 'kpi', label: 'Numeri chiave' },
  { tipo: 'qualifiche', label: 'Aziende per qualifica' },
  { tipo: 'attivita', label: 'Attività' },
  { tipo: 'import', label: 'Ultimi import' },
  { tipo: 'recenti', label: 'Record visti di recente' },
] as const

/** Componente «testo»: Markdown scritto dall'utente, mai HTML. */
export const TESTO_MASSIMO = 4000

export const MAX_MISURE = 3
export const MAX_DIMENSIONI = 3
export const MAX_PER_RIGA = 3
export const MAX_RIGHE = 12

export const funzioni: { value: Funzione; label: string }[] = [
  { value: 'count', label: 'Conteggio' },
  { value: 'sum', label: 'Somma' },
  { value: 'avg', label: 'Media' },
  { value: 'min', label: 'Minimo' },
  { value: 'max', label: 'Massimo' },
]

export const vizLabel: Record<Viz, string> = {
  griglia: 'Griglia',
  barre: 'Barre',
  'barre-stacked': 'Barre stacked',
  linee: 'Linee',
  torta: 'Torta',
}

export type Misura = { colonna?: string | null; funzione: Funzione }

export type Direzione = 'asc' | 'desc'

/** Ordinamento dei gruppi per uno dei campi di raggruppamento; senza, prima misura decrescente. */
export type Ordinamento = { campo: string; direzione: Direzione }

/** Indice del raggruppamento usato per ordinare (0–2), oppure null se si ordina per la prima misura. */
export function indiceOrdinamento(
  c: Pick<Componente, 'dimensioni' | 'ordinamento'>
): number | null {
  const i = c.ordinamento ? c.dimensioni.indexOf(c.ordinamento.campo) : -1
  return i < 0 ? null : i
}

export type Componente = {
  id?: string | null
  titolo?: string | null
  /** Azienda, Contatto oppure Oggetto (allora vale oggettoId). */
  entita: 'Azienda' | 'Contatto' | 'Oggetto'
  /** Componente predefinito (kpi, qualifiche, attivita, import, recenti): senza entità né misure. */
  widget?: string | null
  /** Solo per il componente «testo»: contenuto in Markdown. */
  testo?: string | null
  /** Solo per il componente «testo»: sulla pagina, senza bordo né fascia del titolo. */
  senzaRiquadro?: boolean
  /** Componente che occupa l'intera riga (col-span-full in modifica). */
  pienoRiga?: boolean
  oggettoId?: number | null
  filtro: { filters: Filtro[] }
  /** Raggruppamento: fino a 3 campi, nell'ordine in cui compaiono. */
  dimensioni: string[]
  misure: Misura[]
  /** Facoltativo: ordina per uno dei campi di `dimensioni`. */
  ordinamento?: Ordinamento | null
  viz: Viz
}

export type Definizione = { righe: Componente[][] }

export type Risultato = {
  dimensioniLabel: string[]
  dimensioniTipo: string[]
  misureLabel: string[]
  righe: Record<string, unknown>[]
}

export type DatoComponente = {
  componente: Componente
  risultato: Risultato | null
  errore: string | null
}

export type DashboardSintesi = {
  id: number
  nome: string
  condivisa: boolean
  ownerId: string
  /** La Home originale (id 0): in sola lettura, si personalizza duplicandola. */
  sistema: boolean
  createdAt: string | null
  updatedAt: string | null
}

export type DashboardDettaglio = DashboardSintesi & { definizione: Definizione }

/** Home: sempre una dashboard; `predefinita` è la Home originale (nessuna scelta dell'utente). */
export type HomeDashboard = {
  predefinita: boolean
  dashboard: DashboardSintesi & {
    componenteId: string | null
    definizione: Definizione
  }
  dati: DatoComponente[][]
}

export function componenteVuoto(): Componente {
  return {
    entita: 'Azienda',
    filtro: { filters: [] },
    dimensioni: [],
    misure: [{ funzione: 'count' }],
    viz: 'griglia',
  }
}

/** Un componente di testo vuoto: senza entità né misure, come i predefiniti. */
export function componenteTesto(): Componente {
  return {
    id: `w-testo-${Date.now()}`,
    widget: 'testo',
    testo: '',
    senzaRiquadro: false,
    entita: 'Azienda',
    filtro: { filters: [] },
    dimensioni: [],
    misure: [],
    viz: 'griglia',
  }
}

/** Valore del selettore entità: «Azienda», «Contatto» oppure «oggetto:<id>». */
export function entitaKey(c: Pick<Componente, 'entita' | 'oggettoId'>) {
  return c.entita === 'Oggetto' ? `oggetto:${c.oggettoId ?? 0}` : c.entita
}

export function useDashboards() {
  return useQuery({
    queryKey: ['dashboard', 'elenco'],
    queryFn: async () => (await api.get<DashboardSintesi[]>('/dashboard')).data,
  })
}

export function useDashboardDati(id: number | null) {
  return useQuery({
    queryKey: ['dashboard', 'dati', id],
    queryFn: async () =>
      (
        await api.get<{
          dashboard: DashboardDettaglio
          dati: DatoComponente[][]
        }>(`/dashboard/${id}/dati`)
      ).data,
    enabled: id !== null,
  })
}

export function useHomeDashboard() {
  return useQuery({
    queryKey: ['dashboard', 'home'],
    queryFn: async () => (await api.get<HomeDashboard>('/dashboard/home')).data,
    staleTime: 30_000,
  })
}

export function useCatalogoOggetto(id: number | null | undefined) {
  return useQuery({
    queryKey: ['catalogo', 'oggetto', id],
    queryFn: async () =>
      (await api.get<Colonna[]>(`/oggetti/${id}/catalogo`)).data,
    enabled: !!id,
    staleTime: 60_000,
  })
}

/** Anteprima live di un componente: esegue la spec senza salvarla. */
export function useAnteprima(c: Componente, abilitata: boolean) {
  return useQuery({
    queryKey: ['dashboard', 'anteprima', c],
    queryFn: async () =>
      (await api.post<Risultato>('/dashboard/anteprima', c)).data,
    enabled: abilitata && !c.widget,
    staleTime: 15_000,
    retry: false,
  })
}

/** Imposta (o toglie) la dashboard — o un solo componente — mostrata in home al posto del cruscotto. */
export function useImpostaHome() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (v: {
      dashboardId: number | null
      componenteId?: string | null
    }) => api.put('/dashboard/home', v),
    onSuccess: (_, v) => {
      qc.invalidateQueries({ queryKey: ['dashboard', 'home'] })
      toast.success(
        v.dashboardId === null
          ? 'Home ripristinata alla versione originale'
          : 'Home aggiornata'
      )
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
}

/** Crea una copia personale (privata) di una dashboard — anche della Home di sistema — da modificare. */
export function useClonaDashboard() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (id: number) =>
      (await api.post<{ id: number }>(`/dashboard/${id}/clona`, {})).data,
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['dashboard'] })
      toast.success('Copia creata: ora puoi modificarla')
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
}

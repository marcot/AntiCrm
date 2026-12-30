import { useQuery } from '@tanstack/react-query'
import { api, type Entita, type TipoColonna } from '@/lib/api'

export type Foglio = { nome: string; righe: number }
export type Upload = { fileId: string; nome: string; fogli: Foglio[] }
export type ColonnaFile = {
  indice: number
  nome: string
  /** Lettera della colonna nel foglio (A, B, C…) per ritrovarla in Excel. */ lettera: string
  soloFormule: boolean
  esempi: string[]
  suggerito: string | null
  formula: string | null
}
export type Anteprima = { righe: number; colonne: ColonnaFile[] }
export type Target = { key: string; label: string; gruppo: string }
export type Mapping = { colonna: number; target: string }
export type Trasformazione = {
  colonna: number
  mappa: Record<string, string | null>
  altriVuoti: boolean
}
export type Modalita = 'SoloInserimento' | 'SoloAggiornamento' | 'Upsert'

/** Colonna con formula del foglio trasformata in campo calcolato. */
export type CampoCalcolatoImport = {
  colonna: number
  entita: Entita
  chiave: string
  etichetta: string
  tipo: TipoColonna
  espressione: string
  visibileInLista: boolean
}

/** Esito della traduzione di una formula Excel nell'espressione del campo calcolato.
 * `entitaSuggerita` è valorizzata quando la formula cita campi dell'altra entità (es. colonne del
 * Contatto in un campo Azienda): il campo calcolato va creato su quell'entità. */
export type FormulaTradotta = {
  formula: string | null
  espressione: string | null
  errore: string | null
  entitaSuggerita: Entita | null
  colonne: string[]
  nome: string
}

export type ImportConfig = {
  fileId: string
  nomeFile: string
  foglio: string | null
  mapping: Mapping[]
  trasformazioni: Trasformazione[]
  chiave: string
  modalita: Modalita
  svuotaCelleVuote: boolean
  /** Per colonna: true svuota il campo con una cella vuota, false lo lascia. Senza voce vale svuotaCelleVuote. */
  svuotaVuotiPerColonna: Record<number, boolean>
  /** Per colonna: true sovrascrive un valore già presente, false lo lascia. Senza voce sovrascrive. */
  sovrascriviSeValorizzatoPerColonna: Record<number, boolean>
  creaQualifiche: boolean
  calcolati: CampoCalcolatoImport[]
}

export type Lotto = {
  id: number
  nomeFile: string
  foglio: string | null
  modalita: Modalita
  chiaveCorrispondenza: string
  stato: 'Analizzato' | 'Applicato' | 'Annullato'
  righe: number
  nuovi: number
  aggiornati: number
  invariati: number
  saltati: number
  errori: number
  avvisi: number
  utenteId: string
  creatoIl: string
  applicatoIl: string | null
}

export type EsitoRiga =
  'Nuovo' | 'Aggiornato' | 'Invariato' | 'Saltato' | 'Conflitto' | 'Errore'

export type RigaLotto = {
  numeroRiga: number
  chiave: string | null
  esito: EsitoRiga
  messaggio: string | null
  aziendaId: number | null
  contattoId: number | null
  /** Record già a database citato da un conflitto di P.IVA, chiave esterna o email. */
  conflittoEntita: Entita | null
  conflittoId: number | null
  conflittoEtichetta: string | null
  differenze:
    { campo: string; vecchio: string | null; nuovo: string | null }[] | null
}

export type Modello = {
  id: number
  nome: string
  definizione: {
    mapping: { nome: string; target: string }[]
    trasformazioni?: (Trasformazione & { nome: string })[]
    celleVuote?: { nome: string; svuota: boolean }[]
    sovrascrittura?: { nome: string; sovrascrivi: boolean }[]
    chiave?: string
    modalita?: Modalita
  }
  creatoIl: string
}

export function useTarget() {
  return useQuery({
    queryKey: ['import', 'target'],
    queryFn: async () => (await api.get<Target[]>('/import/target')).data,
    staleTime: 60_000,
  })
}

export function useModelli() {
  return useQuery({
    queryKey: ['import', 'modelli'],
    queryFn: async () => (await api.get<Modello[]>('/import/modelli')).data,
  })
}

export const etichetteModalita: Record<
  Modalita,
  { titolo: string; desc: string }
> = {
  Upsert: {
    titolo: 'Inserisci e aggiorna',
    desc: 'Aggiorna le aziende trovate, crea le altre.',
  },
  SoloAggiornamento: {
    titolo: 'Solo aggiornamento',
    desc: 'Aggiorna le aziende trovate, salta le altre.',
  },
  SoloInserimento: {
    titolo: 'Solo inserimento',
    desc: 'Crea le aziende nuove, salta quelle già presenti.',
  },
}

export const etichetteEsito: Record<EsitoRiga, string> = {
  Nuovo: 'Nuove',
  Aggiornato: 'Aggiornate',
  Invariato: 'Invariate',
  Saltato: 'Saltate',
  Conflitto: 'Conflitti',
  Errore: 'Errori',
}

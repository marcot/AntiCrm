import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '@/lib/api'

export type Conversazione = {
  id: number
  titolo: string
  creatoIl: string
  aggiornatoIl: string
}

export type MessaggioAssistente = {
  id: number
  ruolo: 'utente' | 'assistente'
  contenuto: string
  creatoIl: string
  dati: DatiRicerca | null
}

export type AzioneAssistente = {
  id: number
  tipo:
    | 'report'
    | 'vista'
    | 'dashboard'
    | 'email'
    | 'campo_calcolato'
    | 'aggiornamento_massivo'
    | string
  riepilogo: string
  anteprima: string | null
  stato:
    | 'in_attesa'
    | 'in_esecuzione'
    | 'eseguita'
    | 'annullata'
    | 'scaduta'
    | 'fallita'
    | string
  creatoIl: string
  scadeIl: string
  eseguitoIl: string | null
  risultato: string | null
}

export type DettaglioConversazione = Conversazione & {
  messaggi: MessaggioAssistente[]
  azioni: AzioneAssistente[]
  /** Il server sta elaborando una richiesta: un messaggio utente senza risposta non basta a dirlo. */
  inElaborazione: boolean
}

/** Risultato di una ricerca sola lettura, mostrato nella chat senza salvarlo nello storico. */
export type DatiRicerca = {
  entita: string
  total: number
  columns: string[]
  rows: Record<string, unknown>[]
  /** Per riga, le celle che puntano a una scheda (chiave: nome della colonna). Solo per le analisi. */
  links?: Record<
    string,
    { tipo: 'Azienda' | 'Contatto' | 'Oggetto'; id: number; oggetto?: string }
  >[]
}

export type RispostaInvio = {
  messaggio: MessaggioAssistente
  dati: DatiRicerca | null
  azione: AzioneAssistente | null
}

export type ContestoPagina = {
  tipo: 'Azienda' | 'Contatto' | null
  id: number | null
  percorso: string
}

/** Ricava dal percorso la scheda aperta, così il planner può dire "questa azienda" senza ambiguità. */
export function contestoDaPercorso(percorso: string): ContestoPagina {
  const match = /\/(companies|contacts)\/(\d+)/.exec(percorso)
  if (!match) return { tipo: null, id: null, percorso }
  return {
    tipo: match[1] === 'companies' ? 'Azienda' : 'Contatto',
    id: Number(match[2]),
    percorso,
  }
}

const chiavi = {
  stato: ['assistente', 'stato'] as const,
  conversazioni: ['assistente', 'conversazioni'] as const,
  conversazione: (id: number) => ['assistente', 'conversazioni', id] as const,
  admin: ['assistente', 'admin'] as const,
}

export function useStatoAssistente() {
  return useQuery({
    queryKey: chiavi.stato,
    queryFn: async () =>
      (await api.get<{ attivo: boolean }>('/assistente/stato')).data.attivo,
    staleTime: 60_000,
  })
}

export function useConversazioni(abilitato: boolean) {
  return useQuery({
    queryKey: chiavi.conversazioni,
    queryFn: async () =>
      (await api.get<Conversazione[]>('/assistente/conversazioni')).data,
    enabled: abilitato,
  })
}

export function useConversazione(id: number | null) {
  return useQuery({
    queryKey:
      id === null ? ['assistente', 'nessuna'] : chiavi.conversazione(id),
    queryFn: async () =>
      (await api.get<DettaglioConversazione>(`/assistente/conversazioni/${id}`))
        .data,
    enabled: id !== null,
    refetchInterval: (query) =>
      query.state.data?.inElaborazione ? 2_000 : false,
  })
}

export function useCreaConversazione() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async () =>
      (
        await api.post<Conversazione>('/assistente/conversazioni', {
          titolo: null,
        })
      ).data,
    onSuccess: () => qc.invalidateQueries({ queryKey: chiavi.conversazioni }),
  })
}

export function useInviaMessaggio(conversazioneId: number | null) {
  const qc = useQueryClient()
  const [attesaNascosta, setAttesaNascosta] = useState(false)
  const mutazione = useMutation({
    mutationFn: async (vars: { testo: string; contesto: ContestoPagina }) => {
      if (conversazioneId === null)
        throw new Error('Nessuna conversazione attiva')
      return (
        await api.post<RispostaInvio>(
          `/assistente/conversazioni/${conversazioneId}/messaggi`,
          { testo: vars.testo, contesto: vars.contesto }
        )
      ).data
    },
    onMutate: () => setAttesaNascosta(false),
    // Si attende il ricaricamento della conversazione: finché l'invio è in corso la pagina mostra il prompt in sospeso,
    // e senza attesa ci sarebbe un istante in cui non compare né quello né il messaggio salvato.
    onSuccess: async () => {
      qc.invalidateQueries({ queryKey: chiavi.conversazioni })
      if (conversazioneId !== null) {
        await qc.invalidateQueries({
          queryKey: chiavi.conversazione(conversazioneId),
        })
      }
    },
  })
  /** Nasconde l'indicatore senza annullare l'elaborazione sul server. */
  const annullaAttesa = () => setAttesaNascosta(true)
  return { ...mutazione, annullaAttesa, attesaNascosta }
}

/** Conferma o annulla una proposta. Qualunque scrittura passa da qui: l'assistente non agisce da solo. */
export function useDecidiAzione(conversazioneId: number | null) {
  const qc = useQueryClient()
  const invalida = () => {
    if (conversazioneId !== null) {
      qc.invalidateQueries({ queryKey: chiavi.conversazione(conversazioneId) })
    }
  }
  const conferma = useMutation({
    mutationFn: async (id: number) =>
      (await api.post(`/assistente/azioni/${id}/conferma`)).data,
    onSettled: invalida,
  })
  const annulla = useMutation({
    mutationFn: async (id: number) => {
      await api.post(`/assistente/azioni/${id}/annulla`)
    },
    onSettled: invalida,
  })
  return { conferma, annulla }
}

export function useAdminAssistente(abilitato: boolean) {
  return useQuery({
    queryKey: chiavi.admin,
    queryFn: async () =>
      (await api.get<{ attivo: boolean }>('/admin/assistente')).data.attivo,
    enabled: abilitato,
  })
}

export function useImpostaAdminAssistente() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (attivo: boolean) => {
      await api.put('/admin/assistente', { attivo })
    },
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: chiavi.admin })
      qc.invalidateQueries({ queryKey: chiavi.stato })
    },
  })
}

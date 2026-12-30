import { useQuery } from '@tanstack/react-query'
import { api } from '@/lib/api'

export type StatoPubblicazione = 'NonConfigurata' | 'Ok' | 'Avviso' | 'Errore' | 'DaRicollegare'

export type StatoSharePoint = {
  passo: number
  redirectUri: string
  httpsOk: boolean
  config: {
    tenantId: string | null
    clientId: string | null
    segretoScade: string | null
    segretoImpostato: boolean
    siteId: string | null
    siteNome: string | null
    driveId: string | null
    driveNome: string | null
    cartellaId: string | null
    cartellaPercorso: string | null
    fileId: string | null
    fileNome: string | null
    fileUrl: string | null
    frequenzaMinuti: number
    attiva: boolean
  }
  account: { email: string | null; nome: string | null } | null
  stato: {
    stato: StatoPubblicazione
    motivo: string | null
    azione: string | null
    anomaliaDal: string | null
    ultimoTentativo: string | null
    ultimoSuccesso: string | null
    ultimoControllo: string | null
    prossimoTentativo: string | null
    tentativi: number
    righe: number
    durataMs: number
    inRitardo: boolean
  }
  colonne: { id: string; intestazione: string; inclusa: boolean; obbligatoria: boolean }[]
}

export type Sito = { id: string; nome: string; url: string | null }
export type Libreria = { id: string; nome: string; url: string | null }
export type Elemento = { id: string; nome: string; cartella: boolean; dimensione: number; url: string | null; modificatoDa: string | null }

export const statoSharePointKey = ['sharepoint', 'admin'] as const

/** Stato completo per l'Admin: wizard, motivo e azione da fare. */
export function useStatoSharePoint() {
  return useQuery({
    queryKey: statoSharePointKey,
    queryFn: async () => (await api.get<StatoSharePoint>('/admin/sharepoint')).data,
    refetchInterval: 30_000,
  })
}

/** Cosa vede ogni utente: solo se il foglio condiviso non è aggiornato, e da quando. */
export function useAnomaliaSharePoint() {
  return useQuery({
    queryKey: ['sharepoint', 'stato'],
    queryFn: async () => (await api.get<{ anomalia: boolean; dal: string | null }>('/sharepoint/stato')).data,
    refetchInterval: 60_000,
    staleTime: 30_000,
  })
}

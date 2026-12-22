import { useQuery } from '@tanstack/react-query'
import { api } from '@/lib/api'
import { type DefRelazione } from '@/features/oggetti/api'

/** Oggetto dell'Object Manager: Azienda e Contatto («standard») oppure un Oggetto custom. */
export type OggettoOm = {
  id: number | null
  name: string
  nome: string
  plurale: string
  tipo: 'standard' | 'custom' | 'sistema'
  attivo: boolean
  numeroCampi: number
  numeroRecord: number
  modificabile: boolean
  sistema: boolean
}

export type OrigineCampo =
  | 'core'
  | 'custom'
  | 'calcolato'
  | 'calcolato_sistema'
  | 'relazione'
  | 'sistema'

export type CampoOm = {
  name: string
  etichetta: string
  tipo: string
  origine: OrigineCampo
  opzioni: string[] | null
  obbligatorio: boolean
  visibileInLista: boolean
  default: string | null
  ordine: number
  attivo: boolean
  /** Colore di evidenza corrente (chiave di ColoriEvidenza); null = standard. */
  colore?: string | null
  modificabile: {
    etichetta: boolean
    visibilitaLista: boolean
    default: boolean
    tipo: boolean
  }
  eliminabile: boolean
  motivoNonEliminabile: string | null
  protettoDalCodice: boolean
}

export function useOggettiOm() {
  return useQuery({
    queryKey: ['om', 'oggetti'],
    queryFn: async () =>
      (await api.get<OggettoOm[]>('/admin/object-manager/oggetti')).data,
  })
}

export function useCampiOm(name: string) {
  return useQuery({
    queryKey: ['om', 'campi', name],
    queryFn: async () =>
      (await api.get<CampoOm[]>(`/admin/object-manager/oggetti/${name}/campi`))
        .data,
  })
}

/** Id numerico degli oggetti custom, per le scritture che lo richiedono (campi): codice → id. */
export function useIdOggettiCustom() {
  return useQuery({
    queryKey: ['admin-oggetti'],
    queryFn: async () => {
      const righe = (
        await api.get<{ id: number; codice?: string; name?: string }[]>(
          '/admin/oggetti'
        )
      ).data
      return Object.fromEntries(
        righe.map((o) => [o.name ?? o.codice ?? '', o.id])
      )
    },
  })
}

/** Stessa regola del backend: Developer Name a-z, 0-9 e _, al massimo 64 caratteri. */
export function developerNameDa(testo: string): string {
  return testo
    .toLowerCase()
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .replace(/[^a-z0-9]+/g, '_')
    .replace(/^_|_$/g, '')
    .slice(0, 64)
}

export const DEVELOPER_NAME_VALIDO = /^[a-z0-9_]{1,64}$/

/** Relazione nuova: parte dall'oggetto (o dall'Azienda/Contatto standard) e punta ad Azienda di default. */
export const relazioneNuova = (
  oggetto: OggettoOm,
  oggettoId: number | null
): DefRelazione => ({
  id: 0,
  sorgenteTipo: oggetto.tipo === 'custom' ? 'oggetto' : oggetto.name,
  sorgenteOggettoId: oggettoId,
  destinazioneTipo: 'azienda',
  destinazioneOggettoId: null,
  name: '',
  etichetta: '',
  etichettaInversa: '',
  obbligatoria: false,
  attiva: true,
})

/** Livello di un campo per un ruolo (fase 7, sicurezza di campo). Senza permesso salvato è «Modifica». */
export type LivelloCampo = 'Modifica' | 'SolaLettura' | 'Nascosto'

/** Un campo proteggibile e il suo livello per Admin e per User. */
export type PermessoCampoOm = {
  chiave: string
  etichetta: string
  origine: string
  admin: LivelloCampo
  user: LivelloCampo
}

export function usePermessiCampoOm(name: string) {
  return useQuery({
    queryKey: ['om', 'permessi', name],
    queryFn: async () =>
      (
        await api.get<PermessoCampoOm[]>(
          `/admin/object-manager/oggetti/${name}/permessi-campo`
        )
      ).data,
  })
}

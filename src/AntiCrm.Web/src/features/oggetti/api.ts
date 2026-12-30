import { useMemo } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { api } from '@/lib/api'

export type Oggetto = {
  id: number
  /** Developer Name: nome interno stabile dell'oggetto. */
  name: string
  nome: string
  plurale: string
  campoTitolo: string
  attivo: boolean
}
export type Campo = {
  id: number
  oggettoCustomId: number
  /** Developer Name: nome interno stabile del campo. */
  name: string
  etichetta: string
  tipo: 'Testo' | 'TestoLungo' | 'Numero' | 'Url' | 'Lista' | 'Data' | 'Booleano' | 'Email' | 'AutoNumero' | 'Formula' | 'Valuta' | 'DataOra' | 'Geolocalizzazione' | 'Percentuale' | 'Telefono' | 'ListaMultipla' | 'TestoArea' | 'TestoRich' | 'Ora'
  opzioni: string[] | null
  sistema?: boolean
  legacy?: boolean
  obbligatorio: boolean
  ordine: number
  attivo: boolean
  visibileInLista: boolean
  default: string | null
  unico: boolean
  codiceValuta?: string | null
  scala?: number | null
  formatoAutoNumero?: string | null
  /** Colore con cui evidenziare i valori nelle liste; null = aspetto standard. */
  colore?: string | null
}
export type DefRelazione = {
  id: number
  sorgenteTipo: string
  sorgenteOggettoId: number | null
  destinazioneTipo: string
  destinazioneOggettoId: number | null
  /** Developer Name: nome interno stabile del campo Relazione. */
  name: string
  etichetta: string
  etichettaInversa: string
  obbligatoria: boolean
  attiva: boolean
}
export type RelazioneInEntrataGruppo = {
  key: string
  sorgenteTipo: string
  sorgenteOggettoId: number | null
  sorgenteNome?: string
  label: string
}
export type RecordCustom = {
  id: number
  oggettoCustomId: number
  titolo: string
  name?: string
  version: number
  campi: Record<string, string | number | null>
  createdAt: string
  createdBy: string | null
  updatedAt: string
  updatedBy: string | null
}
export type LinkRecord = {
  definizione: DefRelazione
  direzione: 'uscita' | 'entrata'
  recordId: number
  titolo: string
}
export type Colonna = {
  key: string
  label: string
  tipo: string
  gruppo: string
  defaultVisibile: boolean
  opzioni?: string[] | null
  operatori: string[]
}

export function useOggetti() {
  return useQuery({
    queryKey: ['oggetti'],
    queryFn: async () => (await api.get<Oggetto[]>('/oggetti')).data,
    staleTime: 60_000,
  })
}
export function useOggetto(id: number) {
  return useQuery({
    queryKey: ['oggetto', id],
    queryFn: async () =>
      (await api.get<{ oggetto: Oggetto; campi: Campo[] }>(`/oggetti/${id}`))
        .data,
    enabled: id > 0,
  })
}
export function useOggettoByName(name: string) {
  return useQuery({
    queryKey: ['oggetto-by-name', name],
    queryFn: async () =>
      (
        await api.get<{ oggetto: Oggetto; campi: Campo[] }>(
          `/oggetti/by-name/${encodeURIComponent(name)}`
        )
      ).data,
    enabled: name.length > 0,
  })
}
export function useRelazioni() {
  return useQuery({
    queryKey: ['relazioni'],
    queryFn: async () =>
      (await api.get<DefRelazione[]>('/admin/relazioni')).data,
  })
}
export function useSchemaRelazioni(tipo: string, oggettoId: number | null) {
  const enabled =
    tipo === 'azienda' ||
    tipo === 'contatto' ||
    (tipo === 'oggetto' && oggettoId !== null && oggettoId > 0)
  return useQuery({
    queryKey: ['schema-relazioni', tipo, oggettoId],
    enabled,
    queryFn: async () =>
      (
        await api.get<DefRelazione[]>(
          `/relazioni/schema?tipo=${tipo}${oggettoId === null ? '' : `&oggettoId=${oggettoId}`}`
        )
      ).data,
  })
}

/** Le relazioni entranti sono raggruppate per oggetto sorgente: ogni gruppo diventa un tab del record 1. */
export function useRelazioniInEntrata(
  tipo: string,
  oggettoId: number | null
): { groups: RelazioneInEntrataGruppo[]; error: unknown } {
  const { t } = useI18n()
  const { data: defs = [], error } = useSchemaRelazioni(tipo, oggettoId)
  const { data: oggetti = [] } = useOggetti()
  const groups = useMemo(() => {
    const byObject = new Map<
      string,
      {
        sorgenteTipo: string
        sorgenteOggettoId: number | null
        sorgenteNome?: string
        labels: string[]
      }
    >()
    for (const def of defs) {
      if (
        def.destinazioneTipo !== tipo ||
        def.destinazioneOggettoId !== oggettoId
      )
        continue
      const key = `${def.sorgenteTipo}:${def.sorgenteOggettoId ?? ''}`
      const object =
        def.sorgenteTipo === 'oggetto'
          ? oggetti.find((x) => x.id === def.sorgenteOggettoId)
          : undefined
      const current = byObject.get(key) ?? {
        sorgenteTipo: def.sorgenteTipo,
        sorgenteOggettoId: def.sorgenteOggettoId,
        sorgenteNome: object?.name,
        labels: [],
      }
      if (def.etichettaInversa && !current.labels.includes(def.etichettaInversa))
        current.labels.push(def.etichettaInversa)
      byObject.set(key, current)
    }
    return [...byObject.entries()].map(([key, group]) => ({
      key: `relazione-${key}`,
      sorgenteTipo: group.sorgenteTipo,
      sorgenteOggettoId: group.sorgenteOggettoId,
      sorgenteNome: group.sorgenteNome,
      label:
        group.labels.join(' / ') ||
        (group.sorgenteTipo === 'azienda'
          ? t('nav.companies')
          : group.sorgenteTipo === 'contatto'
            ? t('nav.contacts')
            : oggetti.find((x) => x.id === group.sorgenteOggettoId)?.plurale ??
              t('objects.title')),
    }))
  }, [defs, oggetti, t, tipo, oggettoId])
  return { groups, error }
}

export function percorsoRecord(
  tipo: string,
  oggettoId: number | null,
  id: number,
  nomeOggetto?: string
) {
  return tipo === 'azienda'
    ? `/companies/${id}`
    : tipo === 'contatto'
      ? `/contacts/${id}`
      : oggettoId !== null && nomeOggetto
        ? `/objects/${encodeURIComponent(nomeOggetto)}/${id}`
        : null
}

import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, type Entita } from '@/lib/api'

export type TipoArricchimento = {
  tipo: string
  entita: Entita
  nome: string
  descrizione: string
  risorsa: string
  secondiStimati: number
  nonDisponibile: string | null
  /** Visibile tra gli arricchimenti, ma non selezionabile in una pianificazione. */
  pianificabile: boolean
  /** Richiede parametri: si lancia solo dal suo dialog, non dal menu «Arricchisci». */
  soloDialog?: boolean
}

export type StatoJob =
  'InCoda' | 'InCorso' | 'InPausa' | 'Completato' | 'Annullato' | 'Fallito'

export type Job = {
  id: number
  tipo: string
  entita: Entita
  descrizione: string | null
  stato: StatoJob
  totale: number
  completati: number
  falliti: number
  saltati: number
  utenteId: string
  creatoIl: string
  avviatoIl: string | null
  finitoIl: string | null
  motivoPausa: string | null
  pianificazioneId: number | null
  dopoJobId: number | null
  /** Riepilogo aggregato per job su più record; esito individuale per job singoli. */
  esito: string | null
  /** info | avviso | errore */
  livello: string | null
  /** Record a cui si riferisce il job, quando è su un solo record. */
  record: { entita: Entita; id: number; nome: string } | null
  /** Giorni di frequenza della pianificazione, null se job manuale. */
  frequenzaGiorni: number | null
  /** Quando dovrebbe partire il prossimo giro automatico (calcolato dalla DB), null se non pianificato o mai eseguito. */
  prossimaEsecuzione: string | null
  /** Prossimo tentativo degli item rimandati di un job attivo (ritentativo o controllo programmato); null se nessuno attende. */
  inAttesaFino?: string | null
}

export type JobItem = {
  id: number
  entitaId: number
  nome: string
  stato:
    'InCoda' | 'InCorso' | 'Completato' | 'Fallito' | 'Saltato' | 'Annullato'
  tentativi: number
  avviatoIl: string | null
  finitoIl: string | null
  errore: string | null
  riepilogo: string | null
  risultato: string | null
  prossimoTentativo: string | null
  /** Codice dell'esito esplicito (tassonomia lato API), null finché non è concluso. */
  esito: string | null
  esitoEtichetta: string | null
  esitoLivello: string | null
}

/** Una riga della tabella riassuntiva della scheda del job. */
export type EsitoConteggio = {
  codice: string
  etichetta: string | null
  livello: string | null
  numero: number
}

export type Proposta = {
  id: number
  entita: Entita
  entitaId: number
  aziendaId: number | null
  tipo: string
  campo: string
  valoreAttuale: string | null
  valoreProposto: string | null
  confidenza: number
  evidenze: string | null
  jobItemId: number | null
  jobId: number | null
  stato: 'InAttesa' | 'Applicata' | 'Rifiutata' | 'Superata'
  creataIl: string
  azienda: string | null
  aziendaCitta: string | null
  aziendaProvincia: string | null
  contatto: string | null
}

export type Livello = 'info' | 'avviso' | 'errore'

export type EventoJob = {
  jobId: number
  stato: StatoJob
  totale: number
  completati: number
  falliti: number
  saltati: number
  messaggio: string | null
  itemId: number | null
  /** Presenti quando l'evento è l'esito di un singolo record. */
  tipo: string | null
  entita: Entita | null
  entitaId: number | null
  livello: Livello | null
}

/** Un'operazione di arricchimento su un record (pannello della scheda). */
export type OperazioneRecord = {
  job: Job
  itemId: number
  statoItem:
    'InCoda' | 'InCorso' | 'Completato' | 'Fallito' | 'Saltato' | 'Annullato'
  tentativi: number
  prossimoTentativo: string | null
  avviatoIl: string | null
  finitoIl: string | null
  riepilogo: string | null
  livello: Livello | null
  errore: string | null
  esito: string | null
  esitoEtichetta: string | null
}

export const statiJob: Record<StatoJob, string> = {
  InCoda: 'In coda',
  InCorso: 'In corso',
  InPausa: 'In pausa',
  Completato: 'Completato',
  Annullato: 'Annullato',
  Fallito: 'Fallito',
}

export function useTipi() {
  return useQuery({
    queryKey: ['arricchimenti', 'tipi'],
    queryFn: async () =>
      (await api.get<TipoArricchimento[]>('/arricchimenti/tipi')).data,
    staleTime: 30_000,
  })
}

export function nomeTipo(tipi: TipoArricchimento[] | undefined, tipo: string) {
  return tipi?.find((t) => t.tipo === tipo)?.nome ?? tipo
}

/** Avanzamento in tempo reale di un job (id) o di tutti (0) via Server-Sent Events. */
export function useEventiJob(
  jobId: number | null,
  onEvento?: (e: EventoJob) => void
) {
  const qc = useQueryClient()
  const [ultimo, setUltimo] = useState<EventoJob | null>(null)
  // Il callback più recente: la connessione resta aperta ma il gestore vede sempre lo stato aggiornato.
  const gestore = useRef(onEvento)
  useEffect(() => {
    gestore.current = onEvento
  })
  useEffect(() => {
    if (jobId === null) return
    const es = new EventSource(`/api/jobs/${jobId}/events`, {
      withCredentials: true,
    })
    es.onmessage = (m) => {
      const e = JSON.parse(m.data) as EventoJob
      setUltimo(e)
      gestore.current?.(e)
      qc.invalidateQueries({ queryKey: ['jobs'] })
    }
    return () => es.close()
  }, [jobId]) // eslint-disable-line react-hooks/exhaustive-deps
  return ultimo
}

export function formatDurata(secondi: number) {
  if (secondi < 60) return `${Math.max(1, Math.round(secondi))} secondi`
  const m = Math.round(secondi / 60)
  if (m < 90) return `${m} minuti`
  return `${(m / 60).toFixed(1).replace('.', ',')} ore`
}

export const etichettaCampo: Record<string, string> = {
  email: 'Email',
  ruolo: 'Ruolo',
  attivo: 'Ancora in azienda',
  sito: 'Sito',
  linkedInAzienda: 'Pagina LinkedIn aziendale',
  'aggancio-linkedin': 'Aggancio al profilo LinkedIn',
  'nuovo-contatto': 'Nuovo contatto',
  principale: 'Contatto principale',
  esperienze: 'Esperienze LinkedIn',
  'custom.descrizione_servizi': 'Descrizione servizi',
  'custom.competenze_data_database': 'Competenze data e database',
  'custom.partnership_tecnologiche': 'Partnership tecnologiche',
  'custom.appartenenza_gruppo': 'Appartenenza gruppo',
  'custom.fonti': 'Fonti',
}

export type NuovoContattoProposto = {
  nomeCompleto: string
  ruolo?: string
  linkedIn?: string
}

/** Dati del referente proposto da «Trova referenti», quando il valore è JSON valido. */
export function datiNuovoContatto(
  v: string | null
): NuovoContattoProposto | null {
  if (!v) return null
  try {
    const x = JSON.parse(v) as Partial<NuovoContattoProposto>
    return typeof x.nomeCompleto === 'string'
      ? { nomeCompleto: x.nomeCompleto, ruolo: x.ruolo, linkedIn: x.linkedIn }
      : null
  } catch {
    return null
  }
}

/** Valore proposto in forma leggibile (alcuni campi speciali sono JSON). */
export function valoreLeggibile(campo: string, v: string | null): string {
  if (v === null) return '—'
  // Proposta di sostituire il principale: chi va al posto di chi lo dicono le evidenze.
  if (campo === 'principale')
    return v === 'true' ? 'Sì, diventa il principale' : 'No'
  try {
    if (campo === 'aggancio-linkedin') {
      const x = JSON.parse(v) as {
        url: string
        nome?: string
        headline?: string
      }
      return [x.nome, x.headline, x.url].filter(Boolean).join(' · ')
    }
    if (campo === 'nuovo-contatto') {
      const x = JSON.parse(v) as Record<string, string>
      return [x.nomeCompleto, x.ruolo].filter(Boolean).join(' · ')
    }
    if (campo === 'esperienze') {
      const x = JSON.parse(v) as {
        azienda: string
        ruolo?: string
        attuale: boolean
      }[]
      return x
        .map(
          (e) =>
            `${e.attuale ? '★ ' : ''}${e.azienda}${e.ruolo ? ` (${e.ruolo})` : ''}`
        )
        .join('; ')
    }
  } catch {
    return v
  }
  if (campo === 'attivo')
    return v === 'true' ? 'Sì' : 'No: non lavora più in azienda'
  return v
}

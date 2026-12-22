import { useQuery } from '@tanstack/react-query'
import { api } from '@/lib/api'

export type CampoOdoo = {
  etichetta: string
  campo: string
  resa: 'testo' | 'tipoAccount'
}

/** Configurazione di istanza impostata dall'amministratore (Setup › Odoo). */
export type ConfigOdoo = {
  url: string | null
  database: string | null
  campi: CampoOdoo[]
  /** Se spenta, la sezione non compare nella scheda azienda per nessun utente. */
  mostraNellaScheda: boolean
  /** Se spenta, nessuno può scrivere su Odoo, anche con i permessi sul record. */
  scritturaAbilitata: boolean
  mappature: MappaCampoOdoo[]
  configurata: boolean
}

export type EntitaOdoo = 'azienda' | 'contatto'

/** Un campo AntiCRM (sorgente) scritto nel campo di res.partner (destinazione). */
export type MappaCampoOdoo = {
  entita: EntitaOdoo
  sorgente: string
  destinazione: string
  valoreFisso?: string | null
}

/** Le sorgenti che la mappatura può scrivere: specchio di SorgentiOdoo nel server. */
export const SORGENTI_ODOO: Record<
  EntitaOdoo,
  { chiave: string; etichetta: string }[]
> = {
  azienda: [
    { chiave: 'ragioneSociale', etichetta: 'Ragione sociale' },
    { chiave: 'sito', etichetta: 'Sito' },
    { chiave: 'telefono', etichetta: 'Telefono' },
    { chiave: 'citta', etichetta: 'Città' },
    { chiave: 'provincia', etichetta: 'Provincia' },
    { chiave: 'paese', etichetta: 'Paese' },
    { chiave: 'linkedInAzienda', etichetta: 'LinkedIn aziendale' },
    { chiave: 'note', etichetta: 'Note' },
  ],
  contatto: [
    { chiave: 'nome', etichetta: 'Nome' },
    { chiave: 'cognome', etichetta: 'Cognome' },
    { chiave: 'nomeCompleto', etichetta: 'Nome completo' },
    { chiave: 'telefono', etichetta: 'Telefono' },
    { chiave: 'ruolo', etichetta: 'Ruolo' },
    { chiave: 'linkedIn', etichetta: 'LinkedIn' },
  ],
}

export type RigaOdoo = { etichetta: string; valore: string | null }

export type StatoOdoo =
  | 'nonConfigurato'
  | 'disattivato'
  | 'senzaChiave'
  | 'senzaPiva'
  | 'senzaEmail'
  | 'ok'
  | 'nonTrovato'
  | 'nonAutorizzato'
  | 'nonRaggiungibile'

export type RisultatoOdoo = {
  stato: StatoOdoo
  messaggio: string | null
  righe: RigaOdoo[] | null
  link: string | null
  /** Altre schede di Odoo con la stessa P.IVA oltre a quella mostrata. */
  altri: number
  /** Se l'utente può scrivere su Odoo da questa scheda (scrittura attiva, mappatura, permesso sul record). */
  scrivibile?: boolean
}

export type EsitoRiga = 'uguale' | 'diverso' | 'vuotoInAntiCrm' | 'nuovo'

export type RigaConfronto = {
  destinazione: string
  etichetta: string
  valoreAntiCrm: string | null
  valoreOdoo: string | null
  esito: EsitoRiga
}

export type CandidatoOdoo = {
  id: number
  nome: string | null
  email: string | null
  vat: string | null
}

export type ContattoPrincipaleOdoo = {
  id: number
  nome: string
  email: string | null
  telefono: string | null
  ruolo: string | null
}

/** «aggiorna»: partner trovato. «crea»: nessun partner. «scelta»: più partner, l'utente ne sceglie uno. */
export type ConfrontoOdoo = {
  modo: 'aggiorna' | 'crea' | 'scelta'
  partnerId: number | null
  writeDate: string | null
  righe: RigaConfronto[]
  candidati: CandidatoOdoo[]
  contattoPrincipale?: ContattoPrincipaleOdoo | null
  /** Il Contatto principale c'è già in Odoo: non si propone di crearlo. */
  contattoPrincipaleInOdoo?: boolean
  /**
   * Le note di AntiCRM per il campo comment del partner azienda: in creazione sono il contenuto, in
   * aggiornamento vanno in coda a quelle già presenti.
   */
  note?: string | null
  /** In aggiornamento: il partner ha già le note di AntiCRM, non si propone di aggiungerle. */
  noteInOdoo?: boolean
  /** In aggiornamento: il Contatto principale già presente in Odoo, con il confronto dei suoi campi. */
  contattoInOdoo?: ContattoInOdoo | null
}

export type ContattoInOdoo = {
  partnerId: number
  writeDate: string | null
  righe: RigaConfronto[]
  /** La persona in Odoo sta sotto un'altra azienda: niente confronto, non si modifica da qui. */
  altraAzienda?: string | null
}

/** Il confronto in sola lettura con Odoo, letto solo quando il dialog è aperto. */
export function useConfrontoOdoo(
  entita: EntitaOdoo,
  id: number,
  partnerId: number | undefined,
  aperto: boolean
) {
  return useQuery({
    queryKey: ['odoo', 'confronto', entita, id, partnerId ?? null],
    queryFn: async () =>
      (
        await api.get<ConfrontoOdoo>(
          `/${entita === 'azienda' ? 'aziende' : 'contatti'}/${id}/odoo/confronto`,
          { params: { partnerId } }
        )
      ).data,
    enabled: aperto && id > 0,
    retry: false,
    staleTime: 0,
  })
}

/**
 * Ricerca in Odoo della persona di un contatto, per email. La chiave è nella query: cambiare email rifà la ricerca.
 */
export function useOdooPersona(id: number, email: string | undefined) {
  return useQuery({
    queryKey: ['odoo', 'persona', id, email ?? null],
    queryFn: async () =>
      (await api.get<RisultatoOdoo>(`/contatti/${id}/odoo`)).data,
    enabled: id > 0,
    retry: false,
    staleTime: 5 * 60_000,
  })
}

/**
 * Ricerca in Odoo per la P.IVA dell'azienda. Parte dopo il primo render della scheda e non blocca la pagina.
 * La P.IVA è nella chiave: cambiarla rifà la ricerca.
 */
export function useOdooAzienda(id: number, partitaIva: string | undefined) {
  return useQuery({
    queryKey: ['odoo', 'azienda', id, partitaIva ?? null],
    queryFn: async () =>
      (await api.get<RisultatoOdoo>(`/aziende/${id}/odoo`)).data,
    enabled: id > 0,
    retry: false,
    staleTime: 5 * 60_000,
  })
}

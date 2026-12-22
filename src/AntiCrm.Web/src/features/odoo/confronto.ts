import type { RigaConfronto } from './api'

/**
 * I campi che il dialog seleziona all'apertura: i valori diversi e quelli nuovi. Le righe `vuotoInAntiCrm` non
 * si selezionano: scriverle cancellerebbe un dato in Odoo. Si scrivono solo se l'utente le sceglie.
 */
export function campiPredefiniti(righe: RigaConfronto[]): string[] {
  return righe
    .filter((r) => r.esito === 'diverso' || r.esito === 'nuovo')
    .map((r) => r.destinazione)
}

/** Le righe che svuoterebbero un campo in Odoo: il dialog le segnala. */
export function righeCheCancellano(righe: RigaConfronto[]): RigaConfronto[] {
  return righe.filter((r) => r.esito === 'vuotoInAntiCrm')
}

/** Creare il partner richiede il nome: senza, Odoo rifiuterebbe la creazione. */
export function puoCreare(campi: string[]): boolean {
  return campi.includes('name')
}

/** Cosa scriverà il pulsante del dialog: campi del partner, creazione o aggiornamento del contatto, note. */
export type Invio = {
  creazione: boolean
  campi: number
  creaContatto: boolean
  note: boolean
  campiContatto: number
}

/** «1 campo», «2 campi»: il conteggio con il singolare giusto. */
function campi(n: number, suffisso = ''): string {
  return n === 1 ? `1 campo${suffisso}` : `${n} campi${suffisso}`
}

function elenco(parti: string[]): string {
  return parti.length === 1
    ? parti[0]
    : `${parti.slice(0, -1).join(', ')} e ${parti[parti.length - 1]}`
}

/**
 * L'etichetta del pulsante di invio, con quello che verrà scritto in Odoo. Le note si «aggiungono»: vanno in coda a
 * quelle già presenti nel partner, non le sostituiscono.
 */
export function etichettaInvio(i: Invio): string {
  if (i.creazione)
    return i.creaContatto
      ? `Crea azienda e contatto in Odoo con ${campi(i.campi)}`
      : `Crea in Odoo con ${campi(i.campi)}`
  const parti: string[] = []
  if (i.campi > 0) parti.push(campi(i.campi))
  if (i.campiContatto > 0) parti.push(campi(i.campiContatto, ' del contatto'))
  let testo = parti.length > 0 ? `Aggiorna ${elenco(parti)}` : ''
  if (i.note) testo = testo ? `${testo} e aggiungi le note` : 'Aggiungi le note'
  if (i.creaContatto)
    testo = testo
      ? `${testo} e crea il contatto`
      : 'Crea il contatto principale'
  return testo ? `${testo} in Odoo` : 'Aggiorna 0 campi in Odoo'
}

/** Il messaggio dopo la scrittura, dalla risposta del server. */
export function messaggioEsito(r: {
  creato: boolean
  scritti: number
  contattoCreato: number | null
  noteScritte?: boolean
  contattoAggiornato?: number
}): string {
  if (r.creato)
    return r.contattoCreato
      ? 'Azienda e contatto principale creati in Odoo'
      : 'Partner creato in Odoo'
  const parti: string[] = []
  if (r.scritti > 0)
    parti.push(
      r.scritti === 1 ? '1 campo aggiornato' : `${r.scritti} campi aggiornati`
    )
  if (r.noteScritte) parti.push('note aggiunte')
  if (r.contattoAggiornato) parti.push('contatto principale aggiornato')
  if (r.contattoCreato) parti.push('contatto principale creato')
  if (parti.length === 0) return 'Niente da aggiornare: Odoo era già allineato'
  const testo = elenco(parti)
  return `${testo.charAt(0).toUpperCase()}${testo.slice(1)} in Odoo`
}

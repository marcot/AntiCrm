import type { EntitaOdoo, MappaCampoOdoo } from '@/features/odoo/api'

const NOMI: Record<EntitaOdoo, { plurale: string; scheda: string }> = {
  azienda: { plurale: 'le aziende', scheda: 'azienda' },
  contatto: { plurale: 'i contatti', scheda: 'contatto' },
}

/**
 * Avvisi del Setup sulla scrittura verso Odoo. Il pulsante «Aggiorna/Crea in Odoo» compare solo se
 * l'entità ha almeno una mappatura, e la creazione richiede quella verso «name»: senza, l'interruttore acceso non
 * basta e nella scheda non succede nulla. Con la scrittura spenta non c'è niente da segnalare.
 */
export function avvisiMappature(
  scritturaAbilitata: boolean,
  mappature: MappaCampoOdoo[]
): string[] {
  if (!scritturaAbilitata) return []
  const avvisi: string[] = []
  for (const entita of ['azienda', 'contatto'] as const) {
    const proprie = mappature.filter((m) => m.entita === entita)
    const { plurale, scheda } = NOMI[entita]
    if (proprie.length === 0)
      avvisi.push(
        `Nessun campo scritto verso Odoo per ${plurale}: nella scheda ${scheda} il pulsante «Aggiorna/Crea in Odoo» non compare.`
      )
    else if (!proprie.some((m) => m.destinazione === 'name'))
      avvisi.push(
        `Per ${plurale} manca il campo scritto in «name»: si possono aggiornare i partner già in Odoo, ma non crearne di nuovi.`
      )
  }
  return avvisi
}

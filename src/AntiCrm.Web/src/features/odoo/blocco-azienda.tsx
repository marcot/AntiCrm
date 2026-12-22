import { useOdooAzienda } from './api'
import { SezioneOdoo } from './sezione'

/**
 * Sezione «Odoo» della scheda azienda: il partner si cerca per Partita IVA.
 */
export function BloccoOdoo({
  id,
  partitaIva,
}: {
  id: number
  partitaIva: string | undefined
}) {
  const query = useOdooAzienda(id, partitaIva)
  return (
    <SezioneOdoo entita='azienda' id={id} query={query} chiave='Partita IVA' />
  )
}

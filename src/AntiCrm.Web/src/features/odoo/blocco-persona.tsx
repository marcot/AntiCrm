import { useOdooPersona } from './api'
import { SezioneOdoo } from './sezione'

/**
 * Sezione «Odoo» della scheda contatto: la persona si cerca per email.
 */
export function BloccoOdooPersona({
  id,
  email,
}: {
  id: number
  email: string | undefined
}) {
  const query = useOdooPersona(id, email)
  return <SezioneOdoo entita='contatto' id={id} query={query} chiave='email' />
}

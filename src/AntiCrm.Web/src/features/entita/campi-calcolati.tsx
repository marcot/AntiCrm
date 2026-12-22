import { useQuery } from '@tanstack/react-query'
import {
  api,
  type Entita,
  type TipoColonna,
  type ValoreCalcolato,
} from '@/lib/api'
import type { CampoDef, Sezione } from './campi-form'

type RispostaCampiCalcolati = { totale: number; righe: ValoreCalcolato[] }

/** Valori dei campi calcolati di un record, sempre in sola lettura. */
export function useCampiCalcolati(entita: Entita, id: number) {
  const url =
    entita === 'Azienda'
      ? `/aziende/${id}/campi-calcolati`
      : `/contatti/${id}/campi-calcolati`
  return useQuery({
    queryKey: ['campi-calcolati', entita, id, url],
    queryFn: async () => (await api.get<RispostaCampiCalcolati>(url)).data,
  })
}

/** Inserisce i campi calcolati nella prima sezione, insieme ai campi dell'entità. */
export function aggiungiCampiCalcolati(
  sezioni: Sezione[] | null,
  righe: ValoreCalcolato[] | undefined
): Sezione[] | null {
  if (!sezioni || !righe?.length) return sezioni
  const calcolati: CampoDef[] = righe.map((r) => ({
    key: r.chiave,
    label: r.etichetta,
    tipo: tipoCampo(r.tipo),
    solaLettura: true,
    evidenza: r.evidenza,
  }))
  if (sezioni.length === 0) return [{ titolo: '', campi: calcolati }]
  return sezioni.map((sezione, i) =>
    i === 0 ? { ...sezione, campi: [...sezione.campi, ...calcolati] } : sezione
  )
}

/** Aggiunge i valori calcolati al dizionario usato dal riepilogo e dal form. */
export function valoriCalcolatiDa(
  righe: ValoreCalcolato[] | undefined
): Record<string, string> {
  return Object.fromEntries(
    (righe ?? []).map((r) => [r.chiave, valoreComeStringa(r)])
  )
}

function tipoCampo(tipo: TipoColonna): CampoDef['tipo'] {
  // I campi calcolati attuali non espongono Utente; il fallback mantiene il form robusto
  // se il catalogo aggiungerà quel tipo in futuro.
  return tipo === 'Utente' ? 'Testo' : tipo
}

function valoreComeStringa(r: ValoreCalcolato): string {
  if (r.valore === null || r.valore === undefined) return ''
  if (r.tipo === 'Booleano')
    return r.valore === true || r.valore === 1 || r.valore === 'true'
      ? 'true'
      : 'false'
  return String(r.valore)
}

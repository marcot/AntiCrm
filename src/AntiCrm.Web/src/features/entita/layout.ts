import { useQuery } from '@tanstack/react-query'
import { api } from '@/lib/api'
import type { CampoDef, Sezione } from './campi-form'

/** Una sezione del layout di pagina (fase 7, punto 4): titolo, una o due colonne, campi in ordine. */
export type SezioneLayout = {
  id: string
  titolo: string
  colonne: 1 | 2
  campi: string[]
}

export type RelazioneLayout = {
  chiave: string
  presentazione: 'tab' | 'scheda'
}

/** Il layout per chi legge: senza i campi nascosti per il suo ruolo, e l'elenco di quei campi. */
export type LayoutUtente = {
  sezioni: SezioneLayout[]
  nascosti: string[]
  relazioni?: RelazioneLayout[]
}

/** Separa i gruppi di relazioni entranti secondo la disposizione scelta nel Layout dell'oggetto. */
export function disponiRelazioni<T extends { key: string }>(
  gruppi: T[],
  layout: LayoutUtente | undefined
): { tab: T[]; scheda: T[] } {
  const presentazioni = new Map(
    (layout?.relazioni ?? []).map((relazione) => [
      relazione.chiave,
      relazione.presentazione,
    ])
  )
  return {
    tab: gruppi.filter(
      (gruppo) => (presentazioni.get(gruppo.key) ?? 'tab') === 'tab'
    ),
    scheda: gruppi.filter(
      (gruppo) => presentazioni.get(gruppo.key) === 'scheda'
    ),
  }
}

/**
 * Dispone le sezioni di un form secondo il layout salvato. Prima toglie i campi nascosti per il ruolo di chi legge,
 * anche senza layout. Con un layout: le sezioni nell'ordine salvato, i campi nell'ordine salvato, un campo in una sola
 * sezione; i campi che il layout non nomina vanno in coda, in una sezione «resto», così nessun campo sparisce.
 * Senza layout, le sezioni restano come sono.
 */
export function disponiSezioni(
  sezioni: Sezione[],
  layout: LayoutUtente | undefined,
  titoloResto: string
): Sezione[] {
  const nascosti = new Set(layout?.nascosti ?? [])
  const visibili = sezioni
    .map((s) => ({ ...s, campi: s.campi.filter((c) => !nascosti.has(c.key)) }))
    .filter((s) => s.campi.length > 0)
  if (!layout?.sezioni.length) return visibili

  const perChiave = new Map<string, CampoDef>()
  visibili.forEach((s) => s.campi.forEach((c) => perChiave.set(c.key, c)))
  const piazzati = new Set<string>()
  const risultato: Sezione[] = []
  for (const s of layout.sezioni) {
    const campi = s.campi
      .map((k) => perChiave.get(k))
      .filter((c): c is CampoDef => c !== undefined && !piazzati.has(c.key))
    campi.forEach((c) => piazzati.add(c.key))
    if (campi.length > 0)
      risultato.push({ titolo: s.titolo, colonne: s.colonne, campi })
  }
  const resto = visibili
    .flatMap((s) => s.campi)
    .filter((c) => !piazzati.has(c.key))
  if (resto.length > 0) risultato.push({ titolo: titoloResto, campi: resto })
  return risultato
}

/**
 * Layout per chi legge (filtrato): Azienda, Contatto, o il Developer Name di un oggetto custom. `abilitato` serve a
 * non interrogare il layout finché il nome non è noto (un oggetto ancora in caricamento).
 */
export function useLayoutUtente(name: string, abilitato = true) {
  return useQuery({
    queryKey: ['layout', name],
    queryFn: async () => (await api.get<LayoutUtente>(`/layout/${name}`)).data,
    enabled: abilitato && name !== '',
    staleTime: 60_000,
  })
}

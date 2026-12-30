import type { EntityQuery } from '@/lib/api'
import { usaFiltriInOr, type Filter, type Spec } from './api'

/**
 * Converte la definizione di un report in una Vista dell'oggetto principale.
 *
 * Una Vista conosce i campi del proprio oggetto e, per i Contatti, quelli della loro Azienda (colonne `azienda.*`).
 * Colonne, filtri e ordinamenti sull'oggetto principale passano così come sono; quelli sull'Azienda collegata a un
 * report di Contatti passano come `azienda.<campo>`, se la vista conosce quel campo. Tutto il resto (altri record
 * collegati, relazioni 1:N) non ha corrispondenza e viene scartato: `scartati` dice cosa, così non si perde in silenzio.
 * I report aggregati (raggruppamento o misure) non sono convertibili: producono righe che non sono record.
 *
 * `chiaviVista` sono le chiavi che la vista accetta (catalogo del Contatto); senza, i campi dell'Azienda collegata
 * non si possono verificare e vengono scartati.
 */
export function reportInVista(
  def: Spec,
  chiaviVista?: ReadonlySet<string>
): {
  query: EntityQuery
  scartati: { colonne: number; filtri: Filter[]; ordinamenti: number }
} {
  /** Chiave del campo nella vista, oppure null se la vista non lo può esprimere. */
  const chiave = (istanza: string | undefined, campo: string): string | null => {
    if (istanza === 'radice') return campo
    if (def.radice.tipo !== 'contatto' || !chiaviVista) return null
    const join = def.join.find((j) => j.id === istanza)
    if (!join || join.core !== 'azienda' || join.inversa || join.da !== 'radice') return null
    const k = `azienda.${campo}`
    return chiaviVista.has(k) ? k : null
  }

  const colonne = def.colonne.flatMap((c) => chiave(c.istanza, c.campo) ?? [])
  const filtri = def.filtri.flatMap((f) => {
    const k = chiave(f.istanza, f.campo)
    return k
      ? [{ field: k, op: f.op, ...(f.op === 'isEmpty' || f.op === 'isNotEmpty' ? {} : { value: f.valore }) }]
      : []
  })
  const ordinamenti = def.ordinamento.flatMap((o) => {
    const k = o.campo ? chiave(o.istanza, o.campo) : null
    return k ? [{ field: k, desc: o.desc }] : []
  })
  return {
    query: { filters: filtri, sort: ordinamenti, columns: colonne, page: 1, pageSize: 50 },
    scartati: {
      colonne: def.colonne.length - colonne.length,
      filtri: def.filtri.filter((f) => chiave(f.istanza, f.campo) === null),
      ordinamenti: def.ordinamento.filter((o) => o.campo).length - ordinamenti.length,
    },
  }
}

/**
 * Un report si converte solo se mostra record (nessun raggruppamento né misura) e se i filtri sono tutti in E:
 * una vista combina i filtri solo in E, quindi con un O mostrerebbe record diversi.
 */
export const reportConvertibile = (def: Spec) =>
  def.raggruppamento.length + def.misure.length === 0 &&
  !usaFiltriInOr(def.filtri)

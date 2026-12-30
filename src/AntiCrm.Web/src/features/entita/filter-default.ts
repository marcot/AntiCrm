import type { Colonna } from '@/lib/api'

/** Operatore iniziale coerente con il tipo del campo e con i periodi relativi. */
export function defaultOp(col: Colonna) {
  if (col.tipo === 'Lista' || col.tipo === 'Utente') return 'in'
  if (col.tipo === 'Booleano') return 'eq'
  if (col.tipo === 'Data' || col.tipo === 'DataOra') return 'eq'
  if (
    col.tipo === 'Numero' ||
    col.tipo === 'Valuta' ||
    col.tipo === 'Percentuale'
  )
    return 'gte'
  return 'contains'
}

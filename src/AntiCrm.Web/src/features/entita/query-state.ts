import { z } from 'zod'
import type { EntityQuery, Filtro, Ordinamento } from '@/lib/api'

/** Stato della lista nell'URL: link condivisibili (US-25). */
export const listSearchSchema = z.object({
  q: z.string().optional(),
  f: z.string().optional(),
  s: z.string().optional(),
  c: z.string().optional(),
  p: z.coerce.number().int().min(1).optional(),
  n: z.coerce.number().int().min(10).max(500).optional(),
  v: z.coerce.number().int().optional(),
})

export type ListSearch = z.infer<typeof listSearchSchema>

/** Id riservati alle viste di sistema e allo stato esplicito «Tutti» (le viste salvate partono da 1). */
export const VISTA_TUTTI_ID = -2
export const VISTA_MODIFICATI_ID = -1
export const VISTA_RECENTI_ID = 0

/** Una URL con criteri ma senza vista esplicita si riferisce a tutti i record. */
export function vistaEffettiva(s: ListSearch): number {
  return s.v ?? (s.q || s.f || s.s ? VISTA_TUTTI_ID : VISTA_RECENTI_ID)
}

export function decodeFilters(f: string | undefined): Filtro[] {
  if (!f) return []
  try {
    const parsed = JSON.parse(f)
    return Array.isArray(parsed) ? parsed : []
  } catch {
    return []
  }
}

export function encodeFilters(filters: Filtro[]): string | undefined {
  return filters.length ? JSON.stringify(filters) : undefined
}

export function decodeSort(s: string | undefined): Ordinamento[] {
  if (!s) return []
  return s
    .split(',')
    .filter(Boolean)
    .map((x) =>
      x.startsWith('-')
        ? { field: x.slice(1), desc: true }
        : { field: x, desc: false }
    )
}

export function encodeSort(sort: Ordinamento[]): string | undefined {
  return sort.length
    ? sort.map((x) => (x.desc ? `-${x.field}` : x.field)).join(',')
    : undefined
}

export function toQuery(
  s: ListSearch,
  defaultColumns: string[],
  defaultModified = true
): EntityQuery {
  return {
    q: s.q || undefined,
    filters: decodeFilters(s.f),
    columns: s.c ? s.c.split(',').filter(Boolean) : defaultColumns,
    page: s.p ?? 1,
    pageSize: s.n ?? 50,
    sort: s.s
      ? decodeSort(s.s)
      : defaultModified && s.v === VISTA_MODIFICATI_ID
        ? [{ field: 'updatedAt', desc: true }]
        : [],
    recenti:
      s.v === VISTA_RECENTI_ID ||
      (defaultModified && vistaEffettiva(s) === VISTA_RECENTI_ID),
  }
}

export function fromQuery(q: EntityQuery, vista?: number): ListSearch {
  return {
    q: q.q || undefined,
    f: encodeFilters(q.filters ?? []),
    s: encodeSort(q.sort ?? []),
    c: q.columns?.length ? q.columns.join(',') : undefined,
    p: undefined,
    n: q.pageSize && q.pageSize !== 50 ? q.pageSize : undefined,
    v: vista,
  }
}

export const operatoreLabel: Record<string, string> = {
  contains: 'contiene',
  notContains: 'non contiene',
  eq: 'uguale a',
  neq: 'diverso da',
  startsWith: 'inizia con',
  isEmpty: 'è vuoto',
  isNotEmpty: 'non è vuoto',
  in: 'è uno tra',
  notIn: 'non è tra',
  gt: 'maggiore di',
  gte: 'maggiore o uguale a',
  lt: 'minore di',
  lte: 'minore o uguale a',
  between: 'compreso tra',
}

export const operatoreKey: Record<string, string> = {
  contains: 'filter.contains',
  notContains: 'filter.notContains',
  eq: 'filter.equals',
  neq: 'filter.notEquals',
  startsWith: 'filter.startsWith',
  isEmpty: 'filter.empty',
  isNotEmpty: 'filter.notEmpty',
  in: 'filter.in',
  notIn: 'filter.notIn',
  gt: 'filter.greaterThan',
  gte: 'filter.greaterOrEqual',
  lt: 'filter.lessThan',
  lte: 'filter.lessOrEqual',
  between: 'filter.between',
}

export const senzaValore = (op: string) =>
  op === 'isEmpty' || op === 'isNotEmpty'

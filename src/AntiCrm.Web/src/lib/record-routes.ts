import type { Entita } from '@/lib/api'

/** Base pubblica stabile di Vite e TanStack Router, senza slash finale. */
export const appBasepath = '/app'

/** Unico catalogo dei pattern TanStack Router per le schede dei record. */
export const rotteRecord = {
  Azienda: '/companies/$id',
  Contatto: '/contacts/$id',
  Oggetto: '/objects/$name/$id',
} as const

export type RottaRecordCore =
  (typeof rotteRecord)['Azienda'] | (typeof rotteRecord)['Contatto']

/** Pattern TanStack Router per una delle due entità core. */
export function rottaRecord(entita: Entita): RottaRecordCore {
  return rotteRecord[entita]
}

/**
 * URL concreta della scheda, usata dagli anchor che devono aprirsi in una nuova finestra.
 * Per un oggetto custom `entita` è il suo Developer Name.
 */
export function percorsoRecord(entita: string, id: number): string {
  if (entita === 'Azienda') return `${appBasepath}/companies/${id}`
  if (entita === 'Contatto') return `${appBasepath}/contacts/${id}`
  return `${appBasepath}/objects/${encodeURIComponent(entita)}/${id}`
}

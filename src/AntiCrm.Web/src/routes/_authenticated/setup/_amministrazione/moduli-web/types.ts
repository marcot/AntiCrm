export type ModuloWeb = {
  id: number
  slug: string
  nome: string
  numeroVersione: number
  stato: 'Bozza' | 'Attiva' | 'Archiviata'
  configurazione: string
  htmlTemplate: string
  cssTemplate: string
  versioneInformativaId: number | null
  /** Avvisi di conformità del consenso, calcolati dall'API: non bloccano la pubblicazione. */
  avvisiConformita?: string[]
}

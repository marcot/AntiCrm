/** Storage minimo necessario per salvare una preferenza di colonne. */
export type ColumnPreferenceStorage = Pick<Storage, 'getItem' | 'setItem'>

/** Metadati minimi del catalogo usati per validare e migrare una selezione. */
export type ColumnPreferenceColumn = {
  key: string
  defaultVisibile?: boolean
}

type PersistedColumnPreference = {
  columns: string[]
  catalog: string[]
}

const colonneValide = (
  colonne: readonly string[],
  catalogo: readonly ColumnPreferenceColumn[]
) => {
  const disponibili = new Set(catalogo.map((colonna) => colonna.key))
  return [...new Set(colonne)].filter((key) => disponibili.has(key))
}

/**
 * Mantiene nell'ordine scelto solo le colonne ancora disponibili.
 *
 * @param colonne Selezione salvata o scelta dall'utente.
 * @param catalogo Catalogo corrente della lista.
 * @param defaultColumns Colonne da usare se la selezione non è più valida.
 * @returns Selezione valida con almeno una colonna quando il catalogo non è vuoto.
 */
export function normalizzaColonne(
  colonne: readonly string[],
  catalogo: readonly ColumnPreferenceColumn[],
  defaultColumns: readonly string[]
): string[] {
  const selezionate = colonneValide(colonne, catalogo)
  if (selezionate.length > 0) return selezionate

  const predefinite = colonneValide(defaultColumns, catalogo)
  if (predefinite.length > 0) return predefinite

  return catalogo.slice(0, 1).map((colonna) => colonna.key)
}

/** Costruisce una chiave isolata per utente, lista e vista. */
export function chiaveColonne(
  utenteId: string,
  lista: string,
  vistaId: number
): string {
  return [
    'anticrm',
    'column-preferences',
    encodeURIComponent(utenteId),
    encodeURIComponent(lista),
    String(vistaId),
  ].join(':')
}

/**
 * Legge la selezione locale e filtra le colonne rimosse dal catalogo.
 * I nuovi campi marcati come default vengono aggiunti in coda alla selezione.
 */
export function leggiColonnePersistite(
  storage: ColumnPreferenceStorage | undefined,
  key: string,
  catalogo: readonly ColumnPreferenceColumn[],
  defaultColumns: readonly string[]
): string[] | undefined {
  if (!storage) return undefined

  try {
    const raw = storage.getItem(key)
    if (!raw) return undefined
    const saved = JSON.parse(raw) as PersistedColumnPreference | null
    if (
      !saved ||
      !Array.isArray(saved.columns) ||
      !saved.columns.every((column) => typeof column === 'string') ||
      !Array.isArray(saved.catalog) ||
      !saved.catalog.every((column) => typeof column === 'string')
    ) {
      return undefined
    }

    const nuovePredefinite = catalogo
      .filter(
        (colonna) =>
          colonna.defaultVisibile === true &&
          !saved.catalog.includes(colonna.key)
      )
      .map((colonna) => colonna.key)

    return normalizzaColonne(
      [...saved.columns, ...nuovePredefinite],
      catalogo,
      defaultColumns
    )
  } catch {
    return undefined
  }
}

/** Salva la selezione e lo snapshot del catalogo per riconoscere nuovi default. */
export function salvaColonnePersistite(
  storage: ColumnPreferenceStorage | undefined,
  key: string,
  columns: readonly string[],
  catalogo: readonly ColumnPreferenceColumn[]
): void {
  if (!storage) return

  try {
    const saved: PersistedColumnPreference = {
      columns: [...new Set(columns)],
      catalog: catalogo.map((colonna) => colonna.key),
    }
    storage.setItem(key, JSON.stringify(saved))
  } catch {
    // Una preferenza locale non deve rendere inutilizzabile la lista.
  }
}

/** Restituisce localStorage quando è disponibile e accessibile nel browser. */
export function storageColonne(): ColumnPreferenceStorage | undefined {
  if (typeof window === 'undefined') return undefined

  try {
    return window.localStorage
  } catch {
    return undefined
  }
}

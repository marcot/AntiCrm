import { useEffect, useMemo, useState } from 'react'
import { useI18n } from '@/i18n/provider'
import { RefreshCw, SearchIcon } from 'lucide-react'
import type { Colonna } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { ColonnePicker } from './colonne'
import {
  leggiColonnePersistite,
  normalizzaColonne,
  salvaColonnePersistite,
  storageColonne,
} from './colonne-persistenza'
import { FiltriBar, FiltriBarTrigger } from './filtri'
import {
  VISTA_TUTTI_ID,
  decodeFilters,
  encodeFilters,
  fromQuery,
  toQuery,
  vistaEffettiva,
  type ListSearch,
} from './query-state'
import { VisteMenu, type VistaMenuItem } from './viste'

export type ListToolbarProps = {
  /** Etichetta dell'entità (per i testi di ricerca e aria) */
  entita: string
  /** Catalogo colonne (da useCatalogo) o colonne hardcodate per entità custom */
  catalogo:
    | readonly { key: string; label: string; defaultVisibile?: boolean }[]
    | undefined
  /** Id dell'oggetto custom: le viste usano l'API oggetti invece di quella entità */
  oggettoId?: number
  /** Viste già caricate dalla pagina: abilita il medesimo criterio "modificata" di EntityList */
  viste?: VistaMenuItem[]
  /** Stato di ricerca URL */
  search: ListSearch
  /** Aggiorna lo stato di ricerca (es. per cercare) */
  onSearch: (s: ListSearch) => void
  /** Callback compat per chi gestisce la vista altrove (Lead, Opportunità) */
  onVistaChange?: (id: number | null) => void
  /** Refresh custom (es. refetch TanStack Query): se assente ri-spara la ricerca corrente */
  onRefresh?: () => void
  /** Stato caricamento per disabilitare il refresh */
  isLoading?: boolean
  /** Loading del refresh */
  isRefetching?: boolean
  /** Chiave per memorizzare localmente la selezione delle colonne della lista/vista. */
  columnStorageKey?: string
}

/**
 * Barra strumenti condivisa (viste, filtri, refresh, ricerca, colonne) con stato
 * di ricerca nella URL: usata da Lead, Opportunità e Oggetti custom, che non
 * sono entità registrate e non possono montare EntityList.
 */
export function ListToolbar({
  entita,
  catalogo,
  oggettoId,
  viste,
  search,
  onSearch,
  onVistaChange,
  onRefresh,
  isLoading,
  isRefetching,
  columnStorageKey,
}: ListToolbarProps) {
  const { t } = useI18n()
  const [testo, setTesto] = useState(search.q ?? '')
  const [qPrecedente, setQPrecedente] = useState(search.q)
  if (qPrecedente !== search.q) {
    setQPrecedente(search.q)
    setTesto(search.q ?? '')
  }

  // Ricerca con debounce
  useEffect(() => {
    if ((search.q ?? '') === testo) return
    const timer = setTimeout(
      () =>
        onSearch({
          ...search,
          q: testo || undefined,
          p: undefined,
          v: search.v ?? VISTA_TUTTI_ID,
        }),
      350
    )
    return () => clearTimeout(timer)
  }, [testo]) // eslint-disable-line react-hooks/exhaustive-deps

  const vistaId = vistaEffettiva(search)
  const defaultCols = useMemo(
    () =>
      (catalogo ?? [])
        .filter((c) => c.defaultVisibile !== false)
        .map((c) => c.key),
    [catalogo]
  )
  const storage = storageColonne()
  const colonnePersistite = useMemo(
    () =>
      columnStorageKey
        ? leggiColonnePersistite(
            storage,
            columnStorageKey,
            catalogo ?? [],
            defaultCols
          )
        : undefined,
    [catalogo, columnStorageKey, defaultCols, storage]
  )
  const filters = decodeFilters(search.f)
  const columns = normalizzaColonne(
    search.c
      ? search.c.split(',').filter(Boolean)
      : (colonnePersistite ?? defaultCols),
    catalogo ?? [],
    defaultCols
  )
  const query = useMemo(() => {
    const base = toQuery(search, columns)
    return { ...base, columns }
  }, [search, columns])

  // Con le viste in mano usa il medesimo criterio di EntityList: la vista aperta è
  // "modificata" se la query corrente ne differisce.
  const vista = viste?.find((v) => v.id === vistaId)
  const stessa = (a: typeof query, b: typeof query) =>
    JSON.stringify({ q: a.q ?? '', f: a.filters, s: a.sort, c: a.columns }) ===
    JSON.stringify({ q: b.q ?? '', f: b.filters, s: b.sort, c: b.columns })
  const modificata = viste
    ? !!vista && !stessa(vista.definizione, query)
    : !!search.q || filters.length > 0 || !!search.s

  const apriVista = (v: VistaMenuItem | null) => {
    if (!v) {
      onSearch({ v: VISTA_TUTTI_ID })
      onVistaChange?.(VISTA_TUTTI_ID)
    } else {
      onSearch(fromQuery(v.definizione, v.id))
      onVistaChange?.(v.id)
    }
  }

  return (
    <>
      {/* Barra strumenti */}
      <div className='rounded-lg border border-border bg-card p-3'>
        <div className='flex flex-wrap items-center gap-2'>
          {/* Viste */}
          {oggettoId !== undefined ? (
            <VisteMenu
              oggettoId={oggettoId}
              vistaId={vistaId}
              query={query}
              modificata={modificata}
              onApri={apriVista}
            />
          ) : (
            <VisteMenu
              entita={entita as never}
              vistaId={vistaId}
              query={query}
              modificata={modificata}
              onApri={apriVista}
            />
          )}

          {/* Filtri */}
          <FiltriBarTrigger
            colonne={catalogo as Colonna[]}
            filters={filters}
            onChange={(f) =>
              onSearch({
                ...search,
                f: encodeFilters(f),
                p: undefined,
                // Exiting the implicit "recent records" view must select All explicitly;
                // an undefined view id makes toQuery() reapply the recent-record restriction.
                v: VISTA_TUTTI_ID,
              })
            }
          />

          {/* Refresh */}
          <Button
            variant='outline'
            size='icon'
            className='size-8'
            disabled={isLoading}
            onClick={() => (onRefresh ? onRefresh() : onSearch(search))}
            aria-label={t('list.refresh')}
            title={t('list.refresh')}
          >
            <RefreshCw
              className={isRefetching ? 'animate-spin' : undefined}
              aria-hidden
            />
          </Button>

          {/* Ricerca */}
          <div className='relative w-full sm:w-80'>
            <SearchIcon
              className='pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground'
              aria-hidden
            />
            <Input
              type='search'
              value={testo}
              onChange={(e) => setTesto(e.target.value)}
              placeholder={
                entita === 'Lead'
                  ? t('list.searchLeads')
                  : entita === 'Opportunità'
                    ? t('list.searchOpportunities')
                    : t('list.search')
              }
              className='h-8 ps-8'
              aria-label={t('list.searchAria', {
                entity: entita.toLowerCase(),
              })}
            />
          </div>

          {/* Colonne */}
          <ColonnePicker
            colonne={catalogo as Colonna[]}
            visibili={columns}
            onChange={(c) => {
              const next = normalizzaColonne(c, catalogo ?? [], defaultCols)
              if (columnStorageKey) {
                salvaColonnePersistite(
                  storage,
                  columnStorageKey,
                  next,
                  catalogo ?? []
                )
              }
              onSearch({
                ...search,
                c: next.join(','),
              })
            }}
          />
        </div>
      </div>

      {/* Barra filtri espansa */}
      {filters.length > 0 && (
        <div className='border-b border-border'>
          <FiltriBar
            colonne={catalogo as Colonna[]}
            filters={filters}
            onChange={(f) =>
              onSearch({
                ...search,
                f: encodeFilters(f),
                p: undefined,
                v: VISTA_TUTTI_ID,
              })
            }
          />
        </div>
      )}
    </>
  )
}

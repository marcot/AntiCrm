import { useEffect, useMemo, useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  ArrowDown,
  ArrowUp,
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
  Download,
  FileSpreadsheet,
  FileText,
  Loader2,
  RefreshCw,
  SearchIcon,
  X,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe, useUtenti } from '@/stores/auth-store'
import {
  api,
  entitaPath,
  errorMessage,
  type Colonna,
  type Entita,
  type EntityQuery,
  type Filtro,
  type Ordinamento,
  type QueryResult,
  type Riga,
} from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { rotteRecord, rottaRecord } from '@/lib/record-routes'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { CopiaEmail } from '@/features/entita/copia-email'
import { useCatalogo } from './catalogo'
import { Cella } from './cella'
import { ColonnePicker } from './colonne'
import {
  chiaveColonne,
  leggiColonnePersistite,
  normalizzaColonne,
  salvaColonnePersistite,
  storageColonne,
} from './colonne-persistenza'
import { scaricaExport } from './export'
import { FiltriBar, FiltriBarTrigger } from './filtri'
import {
  fromQuery,
  toQuery,
  VISTA_TUTTI_ID,
  vistaEffettiva,
  type ListSearch,
} from './query-state'
import { useViste, VisteMenu, type VistaMenuItem } from './viste'

/** Selezione per le azioni di massa: id espliciti oppure tutti i risultati della query. */
export type Selezione = { ids: number[]; query?: EntityQuery }

/**
 * La stessa lista dentro un'altra pagina (es. i Contatti nella scheda di un'Azienda): niente titolo di pagina, stato locale
 * (non nell'URL), un filtro fisso mai mostrato e un riquadro con la fascia del titolo al posto delle schede separate.
 */
export type Incorporata = {
  /** Sempre applicato (anche all'esportazione e a «seleziona tutti»), non compare tra i filtri. */
  filtroFisso: Filtro[]
  colonneDefault: string[]
  /** Ordine di partenza, finché l'utente non ordina da un'intestazione. */
  ordinamentoDefault?: Ordinamento[]
  /** Resa propria di una colonna (diversa dalla cella standard), per chiave di colonna. */
  celle?: Record<string, (r: Riga) => React.ReactNode>
  /** Colonne richieste al server ma non mostrate: servono a azioniRiga, decoraNome e classeRiga. */
  colonneSempre?: string[]
  azioniIntestazione?: (data: {
    rows: Riga[]
    totale: number
  }) => React.ReactNode
  azioniRiga?: (r: Riga) => React.ReactNode
  decoraNome?: (r: Riga) => React.ReactNode
  classeRiga?: (r: Riga) => string | undefined
}

type Props = {
  entita: Entita
  titolo: string
  descrizione: string
  search: ListSearch
  onSearch: (s: ListSearch) => void
  azioniTitolo?: React.ReactNode
  incorporata?: Incorporata
  azioniMassa?: (
    sel: Selezione,
    totale: number,
    pulisci: () => void
  ) => React.ReactNode
}

function stessaQuery(a: EntityQuery, b: EntityQuery, defaultColumns: string[]) {
  const norm = (q: EntityQuery) =>
    JSON.stringify({
      q: q.q ?? '',
      f: q.filters ?? [],
      s: q.sort ?? [],
      c: q.columns?.length ? q.columns : defaultColumns,
    })
  return norm(a) === norm(b)
}

/** Colonne con l'id del record collegato, necessarie per il link di Azienda e Contatto principale. */
function idCollegati(colonne: string[]): string[] {
  return colonne.flatMap((k) =>
    k === 'azienda.ragioneSociale'
      ? ['azienda.id']
      : k === 'contattoPrincipale'
        ? ['contattoPrincipaleId']
        : []
  )
}

/** Ragione sociale, Nome e le versioni collegate (Azienda di un Contatto, Contatto principale di un'Azienda) sono link alla scheda. */
function linkCollegato(c: Colonna, r: Riga, entita: Entita) {
  const valore = r[c.key]
  if (valore === null || valore === undefined || valore === '') return null
  const link = (to: string, id: unknown) =>
    id === null || id === undefined ? null : (
      <Link
        to={to}
        params={{ id: String(id) }}
        className='font-medium text-primary underline-offset-2 hover:underline'
      >
        <Cella col={c} value={valore} nomeUtente={() => ''} />
      </Link>
    )
  if (c.key === 'ragioneSociale' && entita === 'Azienda')
    return link(rotteRecord.Azienda, r.id)
  if (c.key === 'nomeCompleto' && entita === 'Contatto')
    return link(rotteRecord.Contatto, r.id)
  if (c.key === 'azienda.ragioneSociale')
    return link(rotteRecord.Azienda, r['azienda.id'])
  if (c.key === 'contattoPrincipale')
    return link(rotteRecord.Contatto, r.contattoPrincipaleId)
  return null
}

export function EntityList({
  entita,
  titolo,
  descrizione,
  search,
  onSearch,
  azioniTitolo,
  incorporata: emb,
  azioniMassa,
}: Props) {
  const { t } = useI18n()
  const { data: catalogo } = useCatalogo(entita)
  const { data: viste = [] } = useViste(entita)
  const me = useMe()
  const { nome: nomeUtente } = useUtenti()
  const vistaId = vistaEffettiva(search)
  const defaultCols = useMemo(
    () =>
      emb?.colonneDefault ??
      (catalogo ?? []).filter((c) => c.defaultVisibile).map((c) => c.key),
    [catalogo, emb?.colonneDefault]
  )
  const chiavePersistenza = chiaveColonne(
    me?.id ?? 'anonymous',
    `entita:${entita}`,
    vistaId
  )
  const storage = storageColonne()
  const colonnePersistite = useMemo(
    () =>
      leggiColonnePersistite(
        storage,
        chiavePersistenza,
        catalogo ?? [],
        defaultCols
      ),
    [catalogo, chiavePersistenza, defaultCols, storage]
  )
  const query = useMemo(() => {
    const base = toQuery(
      search,
      search.c ? defaultCols : (colonnePersistite ?? defaultCols),
      !emb
    )
    return {
      ...base,
      columns: normalizzaColonne(base.columns, catalogo ?? [], defaultCols),
    }
  }, [catalogo, colonnePersistite, defaultCols, emb, search])
  // Il filtro fisso della pagina ospite si aggiunge a quelli scelti dall'utente per ogni richiesta.
  const queryEff = useMemo<EntityQuery>(
    () =>
      emb
        ? {
            ...query,
            filters: [...emb.filtroFisso, ...query.filters],
            sort: query.sort.length
              ? query.sort
              : (emb.ordinamentoDefault ?? []),
          }
        : query,
    [query, emb]
  )
  const richiesta = useMemo<EntityQuery>(() => {
    // Gli id dei record collegati servono a rendere cliccabili azienda e contatto principale: si chiedono ma non si mostrano.
    const extra = [
      ...(emb?.colonneSempre ?? []),
      ...idCollegati(queryEff.columns),
    ]
    return extra.length
      ? { ...queryEff, columns: [...new Set([...queryEff.columns, ...extra])] }
      : queryEff
  }, [queryEff, emb])
  const perKey = useMemo(
    () => new Map((catalogo ?? []).map((c) => [c.key, c])),
    [catalogo]
  )
  const colonne = query.columns
    .map((k) => perKey.get(k))
    .filter((c): c is Colonna => !!c)
  const vista = viste.find((v) => v.id === vistaId)

  const [testo, setTesto] = useState(search.q ?? '')
  const [qPrecedente, setQPrecedente] = useState(search.q)
  if (qPrecedente !== search.q) {
    setQPrecedente(search.q)
    setTesto(search.q ?? '')
  }
  useEffect(() => {
    if ((search.q ?? '') === testo) return
    const t = setTimeout(
      () => onSearch({ ...search, q: testo || undefined, p: undefined }),
      350
    )
    return () => clearTimeout(t)
  }, [testo]) // eslint-disable-line react-hooks/exhaustive-deps

  const [selezionati, setSelezionati] = useState<Set<number>>(new Set())
  const [tuttiRisultati, setTuttiRisultati] = useState(false)
  // Cambiare ricerca, filtro o vista svuota la selezione.
  const pulisci = () => {
    setSelezionati(new Set())
    setTuttiRisultati(false)
  }
  const chiaveFiltri = JSON.stringify([search.q, search.f, search.v])
  const [filtriPrecedenti, setFiltriPrecedenti] = useState(chiaveFiltri)
  if (filtriPrecedenti !== chiaveFiltri) {
    setFiltriPrecedenti(chiaveFiltri)
    setSelezionati(new Set())
    setTuttiRisultati(false)
  }

  const { data, isFetching, isLoading, error, refetch } = useQuery({
    queryKey: ['lista', entita, richiesta],
    enabled: !!catalogo,
    placeholderData: keepPreviousData,
    queryFn: async () =>
      (await api.post<QueryResult>(`/${entitaPath(entita)}/query`, richiesta))
        .data,
  })

  const set = (patch: Partial<ListSearch>) => onSearch({ ...search, ...patch })
  const setQuery = (patch: Partial<EntityQuery>) =>
    onSearch({ ...fromQuery({ ...query, ...patch }, search.v), p: undefined })

  const apriVista = (v: VistaMenuItem | null) => {
    if (!v) return onSearch({ v: VISTA_TUTTI_ID })
    onSearch(fromQuery(v.definizione, v.id))
  }

  const ordina = (key: string) => {
    const cur = query.sort.find((s) => s.field === key)
    const next = !cur
      ? [{ field: key, desc: false }]
      : !cur.desc
        ? [{ field: key, desc: true }]
        : []
    setQuery({ sort: next })
  }

  const [esportando, setEsportando] = useState<string | null>(null)
  const esporta = async (formato: 'csv' | 'xlsx') => {
    setEsportando(formato)
    try {
      await scaricaExport(entita, formato, queryEff)
    } catch (e) {
      toast.error(errorMessage(e, t('list.exportFailed')))
    } finally {
      setEsportando(null)
    }
  }

  const rows = data?.rows ?? []
  const total = data?.total ?? 0
  const pageSize = query.pageSize
  const page = query.page
  const pagine = Math.max(1, Math.ceil(total / pageSize))
  const tuttiPagina =
    rows.length > 0 && rows.every((r) => selezionati.has(r.id))
  const nSel = tuttiRisultati ? total : selezionati.size
  const selezione: Selezione = tuttiRisultati
    ? { ids: [], query: queryEff }
    : { ids: [...selezionati] }
  const dettaglio = rottaRecord(entita)

  const menuEsporta = (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button
          variant='outline'
          size={emb ? 'sm' : undefined}
          disabled={!!esportando || total === 0}
        >
          {esportando ? <Loader2 className='animate-spin' /> : <Download />}
          {t('list.export')}
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align='end'>
        <DropdownMenuItem onClick={() => esporta('xlsx')}>
          <FileSpreadsheet />
          {t('list.excelRows', { count: formatNumero(total) })}
        </DropdownMenuItem>
        <DropdownMenuItem onClick={() => esporta('csv')}>
          <FileText />
          {t('list.csvRows', { count: formatNumero(total) })}
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )

  const strumenti = (
    <div
      className={cn(
        'flex flex-wrap items-center gap-2',
        emb
          ? 'border-b border-border px-5 py-3'
          : 'rounded-lg border border-border bg-card p-3'
      )}
    >
      {!emb && (
        <VisteMenu
          entita={entita}
          vistaId={vistaId}
          query={query}
          modificata={
            !!vista && !stessaQuery(vista.definizione, query, defaultCols)
          }
          onApri={apriVista}
        />
      )}
      <FiltriBarTrigger
        colonne={catalogo ?? []}
        filters={query.filters}
        onChange={(f) => setQuery({ filters: f })}
      />
      <Button
        variant='outline'
        size='icon'
        className='size-8'
        disabled={!catalogo || isFetching}
        onClick={() => {
          void refetch()
        }}
        aria-label={t('list.refresh')}
        title={t('list.refresh')}
      >
        <RefreshCw
          className={isFetching ? 'animate-spin' : undefined}
          aria-hidden
        />
      </Button>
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
            entita === 'Azienda'
              ? t('list.searchCompanies')
              : t('list.searchContacts')
          }
          className='h-8 ps-8'
          aria-label={t('list.searchAria', {
            entity: titolo.toLowerCase(),
          })}
        />
      </div>
      <ColonnePicker
        colonne={catalogo ?? []}
        visibili={query.columns}
        onChange={(c) => {
          const columns = normalizzaColonne(c, catalogo ?? [], defaultCols)
          salvaColonnePersistite(
            storage,
            chiavePersistenza,
            columns,
            catalogo ?? []
          )
          setQuery({ columns })
        }}
      />
    </div>
  )

  const filtri = (
    <FiltriBar
      colonne={catalogo ?? []}
      filters={query.filters}
      onChange={(f) => setQuery({ filters: f })}
    />
  )

  const barraSelezione = nSel > 0 && (
    <div
      className={cn(
        'flex flex-wrap items-center gap-2 border-primary/25 bg-accent/55 px-3 py-2.5 text-sm',
        emb ? 'border-b px-5' : 'rounded-lg border'
      )}
      role='region'
      aria-label={t('list.selectedActions')}
    >
      <span className='font-medium'>
        {t('list.selected', { count: formatNumero(nSel) })}
      </span>
      {!tuttiRisultati && tuttiPagina && total > rows.length && (
        <Button
          variant='link'
          size='sm'
          className='h-auto p-0'
          onClick={() => setTuttiRisultati(true)}
        >
          {t('list.selectAll', { count: formatNumero(total) })}
        </Button>
      )}
      <div className='ms-auto flex flex-wrap gap-2'>
        {azioniMassa?.(selezione, nSel, pulisci)}
        <Button variant='ghost' size='sm' onClick={pulisci}>
          <X />
          {t('list.deselect')}
        </Button>
      </div>
    </div>
  )

  const colonneTotali = colonne.length + 1 + (emb?.azioniRiga ? 1 : 0)

  const tabella = error ? (
    <div
      role='alert'
      className={cn(
        'bg-card p-5',
        !emb && 'rounded-lg border border-destructive/30'
      )}
    >
      <p className='text-destructive'>{errorMessage(error)}</p>
      <Button
        variant='outline'
        size='sm'
        className='mt-3'
        onClick={() => void refetch()}
      >
        {t('common.retry')}
      </Button>
    </div>
  ) : (
    <div
      className={cn(
        'min-w-0 overflow-hidden bg-card',
        emb ? '' : 'min-h-0 flex-1 rounded-lg border border-border',
        isFetching && 'opacity-70 transition-opacity'
      )}
    >
      <Table
        containerClassName={
          // Incorporata nella scheda di un record la tabella cresce quanto serve (la pagina scorre): un'altezza massima
          // con scorrimento interno nascondeva le righe oltre le prime, con la barra invisibile su macOS.
          emb ? 'overflow-x-auto' : 'h-full overflow-auto'
        }
        containerProps={{
          tabIndex: 0,
          role: 'region',
          'aria-label': t('list.tableAria', {
            entity: titolo.toLowerCase(),
          }),
        }}
      >
        <TableHeader className='sticky top-0 z-20 bg-table-header shadow-[0_1px_0_var(--border)]'>
          <TableRow>
            <TableHead className='w-10'>
              <Checkbox
                aria-label={t('list.selectPage')}
                checked={tuttiRisultati || tuttiPagina}
                onCheckedChange={(c) => {
                  setTuttiRisultati(false)
                  const n = new Set(selezionati)
                  rows.forEach((r) => (c ? n.add(r.id) : n.delete(r.id)))
                  setSelezionati(n)
                }}
              />
            </TableHead>
            {colonne.map((c) => {
              const s = query.sort.find((x) => x.field === c.key)
              return (
                <TableHead
                  key={c.key}
                  aria-sort={s ? (s.desc ? 'descending' : 'ascending') : 'none'}
                  scope='col'
                  className='whitespace-nowrap'
                >
                  <button
                    type='button'
                    className='inline-flex items-center gap-1 rounded-sm underline-offset-4 hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none'
                    onClick={() => ordina(c.key)}
                  >
                    {c.label}
                    {s ? (
                      s.desc ? (
                        <ArrowDown className='size-3.5' />
                      ) : (
                        <ArrowUp className='size-3.5' />
                      )
                    ) : null}
                    <span className='sr-only'>
                      {s
                        ? s.desc
                          ? `, ${t('list.sortedDescending')}`
                          : `, ${t('list.sortedAscending')}`
                        : `, ${t('list.sort')}`}
                    </span>
                  </button>
                </TableHead>
              )
            })}
            {emb?.azioniRiga && (
              <TableHead scope='col' className='w-px'>
                <span className='sr-only'>{t('common.actions')}</span>
              </TableHead>
            )}
          </TableRow>
        </TableHeader>
        <TableBody>
          {isLoading || !catalogo
            ? Array.from({ length: 8 }).map((_, i) => (
                <TableRow key={i}>
                  <TableCell colSpan={colonneTotali}>
                    <Skeleton className='h-5 w-full' />
                  </TableCell>
                </TableRow>
              ))
            : rows.map((r: Riga) => (
                <TableRow
                  key={r.id}
                  className={emb?.classeRiga?.(r)}
                  data-state={
                    tuttiRisultati || selezionati.has(r.id)
                      ? 'selected'
                      : undefined
                  }
                >
                  <TableCell>
                    <Checkbox
                      aria-label={`Seleziona riga ${String(r[colonne[0]?.key ?? 'id'] ?? r.id)}`}
                      checked={tuttiRisultati || selezionati.has(r.id)}
                      onCheckedChange={(c) => {
                        if (tuttiRisultati) return
                        const n = new Set(selezionati)
                        if (c) n.add(r.id)
                        else n.delete(r.id)
                        setSelezionati(n)
                      }}
                    />
                  </TableCell>
                  {colonne.map((c, i) => (
                    <TableCell key={c.key} className='py-2'>
                      {i === 0 ? (
                        <span className='inline-flex flex-wrap items-center gap-x-2 gap-y-1'>
                          <Link
                            to={dettaglio}
                            params={{ id: String(r.id) }}
                            className='font-medium text-primary underline-offset-2 hover:underline'
                          >
                            <Cella
                              col={c}
                              value={r[c.key]}
                              nomeUtente={nomeUtente}
                              mostraCopia={false}
                            />
                          </Link>
                          {c.tipo === 'Email' && (
                            <CopiaEmail
                              email={r[c.key] == null ? null : String(r[c.key])}
                            />
                          )}
                          {emb?.decoraNome?.(r)}
                        </span>
                      ) : (
                        (emb?.celle?.[c.key]?.(r) ??
                        linkCollegato(c, r, entita) ?? (
                          <Cella
                            col={c}
                            value={r[c.key]}
                            nomeUtente={nomeUtente}
                          />
                        ))
                      )}
                    </TableCell>
                  ))}
                  {emb?.azioniRiga && (
                    <TableCell className='py-2 text-end whitespace-nowrap'>
                      {emb.azioniRiga(r)}
                    </TableCell>
                  )}
                </TableRow>
              ))}
          {!isLoading && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={colonneTotali} className='h-40 text-center'>
                <p className='font-medium'>
                  {t('common.noResults')}
                  {query.filters.length || query.q
                    ? ` ${t('list.withCriteria')}`
                    : ''}
                  .
                </p>
                <p className='mt-1 text-sm text-muted-foreground'>
                  {query.filters.length || query.q
                    ? t('list.modifyCriteria')
                    : t('list.emptyDescription')}
                </p>
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
    </div>
  )

  const paginazione = (
    <nav
      className={cn(
        'flex flex-col gap-3 text-sm sm:flex-row sm:flex-wrap sm:items-center sm:justify-between',
        emb && 'border-t border-border px-5 py-3'
      )}
      aria-label={t('list.pagination')}
    >
      <p className='text-muted-foreground'>
        {total === 0
          ? t('list.results', { count: '0' })
          : t('list.range', {
              from: formatNumero((page - 1) * pageSize + 1),
              to: formatNumero(Math.min(page * pageSize, total)),
              count: formatNumero(total),
            })}
      </p>
      <div className='flex items-center justify-between gap-1 sm:justify-end sm:gap-2'>
        <label className='flex items-center gap-2 text-muted-foreground'>
          <span className='sm:hidden'>{t('list.rows')}</span>
          <span className='hidden sm:inline'>{t('list.rowsPerPage')}</span>
          <Select
            value={String(pageSize)}
            onValueChange={(v) => set({ n: Number(v), p: undefined })}
          >
            <SelectTrigger className='h-8 w-20'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {[25, 50, 100, 200].map((n) => (
                <SelectItem key={n} value={String(n)}>
                  {n}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </label>
        <Button
          variant='outline'
          size='icon'
          className='hidden size-8 sm:inline-flex'
          disabled={page <= 1}
          onClick={() => set({ p: 1 })}
          aria-label={t('list.firstPage')}
          title={t('list.firstPage')}
        >
          <ChevronsLeft />
        </Button>
        <Button
          variant='outline'
          size='icon'
          className='size-8'
          disabled={page <= 1}
          onClick={() => set({ p: page - 1 })}
          aria-label={t('list.previousPage')}
        >
          <ChevronLeft />
        </Button>
        <span className='tabular-nums'>
          {page} / {pagine}
        </span>
        <Button
          variant='outline'
          size='icon'
          className='size-8'
          disabled={page >= pagine}
          onClick={() => set({ p: page + 1 })}
          aria-label={t('list.nextPage')}
        >
          <ChevronRight />
        </Button>
        <Button
          variant='outline'
          size='icon'
          className='hidden size-8 sm:inline-flex'
          disabled={page >= pagine}
          onClick={() => set({ p: pagine })}
          aria-label={t('list.lastPage')}
          title={t('list.lastPage')}
        >
          <ChevronsRight />
        </Button>
      </div>
    </nav>
  )

  const annuncio = (
    <p className='sr-only' aria-live='polite'>
      {isLoading
        ? t('common.loading')
        : t('list.results', { count: formatNumero(total) })}
    </p>
  )

  if (emb)
    return (
      <section className='min-w-0 overflow-hidden rounded-lg border border-border bg-card'>
        <div className='flex flex-wrap items-center gap-3 border-b border-border bg-table-header px-5 py-3.5'>
          <div className='min-w-0'>
            <h2 className='font-semibold'>{titolo}</h2>
            <p className='text-xs text-muted-foreground'>
              {t('list.results', { count: formatNumero(total) })}
            </p>
          </div>
          <div className='ms-auto flex flex-wrap items-center gap-2'>
            {menuEsporta}
            {emb.azioniIntestazione?.({ rows, totale: total })}
          </div>
        </div>
        {strumenti}
        {query.filters.length > 0 || catalogo ? (
          <div className='border-b border-border px-5 py-2.5'>{filtri}</div>
        ) : null}
        {barraSelezione}
        {annuncio}
        {tabella}
        {paginazione}
      </section>
    )

  return (
    <>
      <PageHeader />
      <Main fluid fixed className='flex flex-col gap-6'>
        <PageTitle title={titolo} desc={descrizione}>
          {azioniTitolo}
          {menuEsporta}
        </PageTitle>
        {strumenti}
        {filtri}
        {barraSelezione}
        {annuncio}
        {tabella}
        {paginazione}
      </Main>
    </>
  )
}

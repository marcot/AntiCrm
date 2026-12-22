import { useMemo, useState } from 'react'
import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  ArrowDown,
  ArrowUp,
  Boxes,
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
  Download,
  FileSpreadsheet,
  FileText,
  Loader2,
  MailCheck,
  Pencil,
  Plus,
  Share2,
  Trash2,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe, useUtenti } from '@/stores/auth-store'
import { api, errorMessage, fieldErrors, type Colonna } from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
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
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import {
  barraScheda,
  testataScheda,
  titoloScheda,
} from '@/components/layout/testata-scheda'
import { AzioniRecordButtons } from '@/features/azioni/action-buttons'
import { CondividiDialog } from '@/features/condivisione/condividi-dialog'
import { AggiornamentoMassivoDialog } from '@/features/entita/aggiornamento-massivo'
import {
  CampiForm,
  testoValore,
  type CampoDef,
} from '@/features/entita/campi-form'
import { Cella } from '@/features/entita/cella'
import {
  chiaveColonne,
  leggiColonnePersistite,
  normalizzaColonne,
  storageColonne,
} from '@/features/entita/colonne-persistenza'
import { CopiaEmail } from '@/features/entita/copia-email'
import { EliminaSelezione } from '@/features/entita/elimina-selezione'
import { scaricaBlob } from '@/features/entita/export'
import {
  disponiRelazioni,
  disponiSezioni,
  useLayoutUtente,
} from '@/features/entita/layout'
import { ListToolbar } from '@/features/entita/list-toolbar'
import {
  encodeSort,
  toQuery,
  vistaEffettiva,
  type ListSearch,
} from '@/features/entita/query-state'
import {
  CampiScheda,
  CampoScheda,
  PannelloScheda,
  Riepilogo,
} from '@/features/entita/scheda'
import { AuditBox, Storico } from '@/features/entita/storico'
import { useVisteOggetto } from '@/features/entita/viste'
import {
  type Campo,
  type DefRelazione,
  type RecordCustom,
  useOggettoByName,
  useRelazioniInEntrata,
  useSchemaRelazioni,
} from './api'
import { risolviDefault } from './default-data'
import { RelazioniCard, RelazioniGriglia, RelazioneInput } from './relazioni'

type Risultato = {
  total: number
  rows: Record<string, string | number | null>[]
  columns: string[]
}
const toForm = (r?: RecordCustom) =>
  Object.fromEntries(
    Object.entries(r?.campi ?? {}).map(([k, v]) => [
      k,
      v == null ? '' : String(v),
    ])
  )
const descrittori = (fields: Campo[]): CampoDef[] =>
  fields.map((x) => ({
    key: x.name,
    label: x.etichetta,
    tipo: x.tipo,
    evidenza: x.colore,
    opzioni: x.opzioni ?? [],
    obbligatorio: x.obbligatorio,
  }))

/**
 * Lista di un oggetto custom: stessa lingua di Aziende/Contatti (PageTitle,
 * toolbar condivisa, tabella con intestazioni ordinabili, paginazione) con lo
 * stato di ricerca nella URL.
 */
export function ListaOggetto({
  name,
  search,
  onSearch,
}: {
  name: string
  search: ListSearch
  onSearch: (s: ListSearch) => void
}) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const me = useMe()
  const { nome: nomeUtente } = useUtenti()
  const { data, error } = useOggettoByName(name)
  const tipo = data?.oggetto.id ?? 0
  const [nuovo, setNuovo] = useState(false)
  const [selezionati, setSelezionati] = useState<number[]>([])
  const [tuttiRisultati, setTuttiRisultati] = useState(false)
  const [programmaControllo, setProgrammaControllo] = useState(false)
  const [confermaBozzeInviate, setConfermaBozzeInviate] = useState(false)

  const { data: cat = [] } = useQuery({
    queryKey: ['oggetto-cat', tipo],
    queryFn: async () =>
      (await api.get<Colonna[]>(`/oggetti/${tipo}/catalogo`)).data,
    enabled: !!data,
  })
  const defaultCols = useMemo(
    () => cat.filter((c) => c.defaultVisibile).map((c) => c.key),
    [cat]
  )
  const vistaId = vistaEffettiva(search)
  const chiavePersistenza = chiaveColonne(
    me?.id ?? 'anonymous',
    `oggetto:${tipo}`,
    vistaId
  )
  const storage = storageColonne()
  const colonnePersistite = useMemo(
    () => leggiColonnePersistite(storage, chiavePersistenza, cat, defaultCols),
    [cat, chiavePersistenza, defaultCols, storage]
  )
  const query = useMemo(() => {
    const base = toQuery(
      search,
      search.c ? defaultCols : (colonnePersistite ?? defaultCols)
    )
    return {
      ...base,
      columns: normalizzaColonne(base.columns, cat, defaultCols),
    }
  }, [cat, colonnePersistite, defaultCols, search])
  const perKey = useMemo(() => new Map(cat.map((c) => [c.key, c])), [cat])
  const colonne = query.columns
    .map((k) => perKey.get(k))
    .filter((c): c is Colonna => !!c)
  const { data: viste = [] } = useVisteOggetto(tipo)

  const {
    data: results,
    isFetching,
    isLoading,
    error: queryError,
    refetch,
  } = useQuery({
    queryKey: ['oggetto-query', tipo, query],
    queryFn: async () =>
      (await api.post<Risultato>(`/oggetti/${tipo}/query`, query)).data,
    enabled: !!data && cat.length > 0,
    placeholderData: keepPreviousData,
  })

  const set = (patch: Partial<ListSearch>) => onSearch({ ...search, ...patch })

  const ordina = (key: string) => {
    const cur = query.sort.find((s) => s.field === key)
    const next = !cur
      ? [{ field: key, desc: false }]
      : !cur.desc
        ? [{ field: key, desc: true }]
        : []
    set({ s: encodeSort(next), p: undefined })
  }

  const [esportando, setEsportando] = useState<string | null>(null)
  const esporta = async (formato: 'csv' | 'xlsx') => {
    setEsportando(formato)
    try {
      const r = await api.post(
        `/oggetti/${tipo}/export`,
        { query: { ...query, page: 1 } },
        { params: { format: formato }, responseType: 'blob' }
      )
      const cd = String(r.headers['content-disposition'] ?? '')
      const m = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(cd)
      scaricaBlob(
        r.data as Blob,
        decodeURIComponent(
          m?.[1] ??
            m?.[2] ??
            `${data?.oggetto.name ?? 'esportazione'}.${formato}`
        )
      )
    } catch (e) {
      toast.error(errorMessage(e, t('list.exportFailed')))
    } finally {
      setEsportando(null)
    }
  }

  const controllaConsegna = useMutation({
    mutationFn: async () => {
      const usaVista = selezionati.length === 0 || tuttiRisultati
      const selezione = usaVista ? { ids: [], query } : { ids: selezionati }
      return (
        await api.post<{
          jobId: number | null
          accodate: number
          giaInCorso: number
          escluse: number
          bozzeDaConfermare: number
        }>('/email/attivita/controlla-consegna-massa', {
          ...selezione,
          confermaBozzeInviate,
        })
      ).data
    },
    onSuccess: async (esito) => {
      setProgrammaControllo(false)
      setConfermaBozzeInviate(false)
      setSelezionati([])
      setTuttiRisultati(false)
      if (esito.accodate > 0) {
        toast.success(
          t('outlookDeliveryCheck.bulkQueued', { count: esito.accodate }),
          {
            description:
              esito.escluse > 0
                ? t('outlookDeliveryCheck.bulkSkipped', {
                    count: esito.escluse,
                  })
                : undefined,
          }
        )
      } else {
        toast.info(
          esito.bozzeDaConfermare > 0
            ? t('outlookDeliveryCheck.draftsNeedConfirmation', {
                count: esito.bozzeDaConfermare,
              })
            : t('outlookDeliveryCheck.noneQueued')
        )
      }
      await qc.invalidateQueries({ queryKey: ['oggetto-query', tipo] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  if (error)
    return (
      <>
        <PageHeader />
        <Main className='grid gap-5 [&>*]:min-w-0'>
          <p role='alert'>
            {t('objects.unavailable', { error: errorMessage(error) })}
          </p>
        </Main>
      </>
    )

  const rows = results?.rows ?? []
  const total = results?.total ?? 0
  const paginaSelezionata =
    rows.length > 0 && rows.every((r) => selezionati.includes(Number(r.id)))
  const page = query.page
  const pageSize = query.pageSize
  const pagine = Math.max(1, Math.ceil(total / pageSize))

  const menuEsporta = (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant='outline' disabled={!!esportando || total === 0}>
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

  const tabella = queryError ? (
    <div
      role='alert'
      className='rounded-lg border border-destructive/30 bg-card p-5'
    >
      <p className='text-destructive'>
        {t('objects.listUnavailable', { error: errorMessage(queryError) })}
      </p>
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
        'min-h-0 min-w-0 flex-1 overflow-hidden rounded-lg border border-border bg-card',
        isFetching && 'opacity-70 transition-opacity'
      )}
    >
      <Table
        containerClassName='h-full overflow-auto'
        containerProps={{
          tabIndex: 0,
          role: 'region',
          'aria-label': t('list.tableAria', {
            entity: (data?.oggetto.plurale ?? t('objects.title')).toLowerCase(),
          }),
        }}
      >
        <TableHeader className='sticky top-0 z-20 bg-table-header shadow-[0_1px_0_var(--border)]'>
          <TableRow>
            <TableHead className='w-10'>
              <Checkbox
                aria-label={t('list.selectPage')}
                checked={paginaSelezionata}
                onCheckedChange={(v) => {
                  const idPagina = rows.map((r) => Number(r.id))
                  if (v !== true) setTuttiRisultati(false)
                  setSelezionati((prev) =>
                    v === true
                      ? [...new Set([...prev, ...idPagina])]
                      : prev.filter((id) => !idPagina.includes(id))
                  )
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
          </TableRow>
        </TableHeader>
        <TableBody>
          {isLoading || cat.length === 0
            ? Array.from({ length: 8 }).map((_, i) => (
                <TableRow key={i}>
                  <TableCell colSpan={Math.max(1, colonne.length) + 1}>
                    <Skeleton className='h-5 w-full' />
                  </TableCell>
                </TableRow>
              ))
            : rows.map((r) => (
                <TableRow key={String(r.id)}>
                  <TableCell className='py-2'>
                    <Checkbox
                      aria-label={t('bulk.selezionaRiga')}
                      checked={selezionati.includes(Number(r.id))}
                      onCheckedChange={(v) => {
                        setTuttiRisultati(false)
                        setSelezionati((prev) =>
                          v === true
                            ? [...prev, Number(r.id)]
                            : prev.filter((id) => id !== Number(r.id))
                        )
                      }}
                    />
                  </TableCell>
                  {colonne.map((c, i) => (
                    <TableCell key={c.key} className='py-2'>
                      {i === 0 ? (
                        <span className='inline-flex items-center gap-1'>
                          <Link
                            to='/objects/$name/$id'
                            params={{
                              name: data?.oggetto.name ?? name,
                              id: String(r.id),
                            }}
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
                        </span>
                      ) : (
                        <Cella
                          col={c}
                          value={r[c.key]}
                          nomeUtente={nomeUtente}
                        />
                      )}
                    </TableCell>
                  ))}
                </TableRow>
              ))}
          {!isLoading && cat.length > 0 && rows.length === 0 && (
            <TableRow>
              <TableCell
                colSpan={Math.max(1, colonne.length) + 1}
                className='h-40 text-center'
              >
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
      className='flex flex-col gap-3 text-sm sm:flex-row sm:flex-wrap sm:items-center sm:justify-between'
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

  return (
    <>
      <PageHeader />
      <Main fluid fixed className='flex flex-col gap-6'>
        <PageTitle
          title={data?.oggetto.plurale ?? t('objects.title')}
          desc={t('objects.description')}
        >
          <Button onClick={() => setNuovo(true)}>
            <Plus />
            {t('objects.newRecord', {
              name: data?.oggetto.nome.toLowerCase() ?? t('common.record'),
            })}
          </Button>
          {data?.oggetto.name === 'attivita' && (
            <>
              <Button
                variant='outline'
                onClick={() => setProgrammaControllo(true)}
                disabled={
                  total === 0 || isLoading || controllaConsegna.isPending
                }
              >
                <MailCheck />
                {selezionati.length > 0 && !tuttiRisultati
                  ? t('outlookDeliveryCheck.selectionAction')
                  : t('outlookDeliveryCheck.viewAction')}
              </Button>
              <ConfirmDialog
                open={programmaControllo}
                onOpenChange={setProgrammaControllo}
                title={t('outlookDeliveryCheck.bulkTitle')}
                desc={t('outlookDeliveryCheck.bulkConfirm')}
                confirmText={t('outlookDeliveryCheck.schedule')}
                isLoading={controllaConsegna.isPending}
                handleConfirm={() => controllaConsegna.mutate()}
              >
                <label className='flex items-start gap-2 text-sm'>
                  <Checkbox
                    checked={confermaBozzeInviate}
                    onCheckedChange={(checked) =>
                      setConfermaBozzeInviate(checked === true)
                    }
                  />
                  <span>{t('outlookDeliveryCheck.includeDrafts')}</span>
                </label>
              </ConfirmDialog>
            </>
          )}
          {menuEsporta}
        </PageTitle>
        {data && (
          <ListToolbar
            entita={data.oggetto.plurale}
            catalogo={cat}
            oggettoId={tipo}
            viste={viste}
            search={search}
            onSearch={onSearch}
            onRefresh={() => void refetch()}
            isLoading={!cat.length}
            isRefetching={isFetching}
            columnStorageKey={chiavePersistenza}
          />
        )}
        {annuncio}
        {(selezionati.length > 0 || tuttiRisultati) && data && (
          <div className='flex flex-wrap items-center gap-2'>
            {tuttiRisultati ? (
              <AggiornamentoMassivoDialog
                oggettoId={tipo}
                selezione={{ ids: [], query }}
                n={total}
              />
            ) : (
              <AggiornamentoMassivoDialog
                oggettoId={tipo}
                selezione={{ ids: selezionati }}
                n={selezionati.length}
              />
            )}
            <EliminaSelezione
              url={`/oggetti/${tipo}/records/cancella-massa`}
              selezione={
                tuttiRisultati ? { ids: [], query } : { ids: selezionati }
              }
              n={tuttiRisultati ? total : selezionati.length}
              onDone={() => {
                setSelezionati([])
                setTuttiRisultati(false)
              }}
              invalida={[['oggetto-query', tipo]]}
              conferma={(count) => t('objects.confirmDeleteMany', { count })}
              esito={(count) => t('objects.deletedMany', { count })}
            />
            <Button
              variant='ghost'
              size='sm'
              onClick={() => {
                setSelezionati([])
                setTuttiRisultati(false)
              }}
            >
              {t('list.deselect')}
            </Button>
          </div>
        )}
        {paginaSelezionata && !tuttiRisultati && total > rows.length && (
          <div className='text-sm text-muted-foreground'>
            <Button
              variant='link'
              className='h-auto p-0'
              onClick={() => setTuttiRisultati(true)}
            >
              {t('list.selectAll', { count: formatNumero(total) })}
            </Button>
          </div>
        )}
        {tuttiRisultati && (
          <div className='text-sm text-muted-foreground'>
            {t('bulk.tuttiSelezionati', { count: formatNumero(total) })}
          </div>
        )}
        {tabella}
        {paginazione}
        {nuovo && data && (
          <NuovoRecordDialog
            open
            onOpenChange={setNuovo}
            tipo={tipo}
            name={data.oggetto.name}
            nome={data.oggetto.nome}
            campi={data.campi}
          />
        )}
      </Main>
    </>
  )
}

export function DettaglioOggetto({ name, id }: { name: string; id: number }) {
  const { t } = useI18n()
  const [condividi, setCondividi] = useState(false)
  const [elimina, setElimina] = useState(false)
  const [programmaControllo, setProgrammaControllo] = useState(false)
  const { data: meta, error: metaError } = useOggettoByName(name)
  const tipo = meta?.oggetto.id ?? 0
  const { data: layoutOggetto } = useLayoutUtente(name)
  // Le sezioni della scheda: il layout dell'oggetto, senza i campi nascosti per il ruolo (fase 7, punto 4).
  const sezioniRecord = useMemo(
    () =>
      disponiSezioni(
        [
          {
            titolo: meta?.oggetto.nome ?? '',
            campi: descrittori(meta?.campi ?? []),
          },
        ],
        layoutOggetto,
        t('objectManager.layoutAltriCampi')
      ),
    [meta, layoutOggetto, t]
  )
  const { groups: relazioniInEntrata } = useRelazioniInEntrata('oggetto', tipo)
  const { tab: relazioniTab, scheda: relazioniScheda } = useMemo(
    () => disponiRelazioni(relazioniInEntrata, layoutOggetto),
    [relazioniInEntrata, layoutOggetto]
  )
  const { data: record, error: recordError } = useQuery({
    queryKey: ['record-oggetto', tipo, id],
    queryFn: async () =>
      (await api.get<RecordCustom>(`/oggetti/${tipo}/records/${id}`)).data,
    enabled: tipo > 0,
  })
  const { data: calcolati } = useQuery({
    queryKey: ['calcolati-oggetto', tipo, id],
    queryFn: async () =>
      (
        await api.get<{
          righe: { chiave: string; etichetta: string; valore: unknown }[]
        }>(`/oggetti/${tipo}/records/${id}/campi-calcolati`)
      ).data,
    enabled: !!record,
  })
  const [edit, setEdit] = useState(false)
  const navigate = useNavigate()
  const qc = useQueryClient()
  const aggiornaVersione = (version: number) => {
    qc.setQueryData<RecordCustom>(['record-oggetto', tipo, id], (corrente) =>
      corrente ? { ...corrente, version } : corrente
    )
  }
  const remove = useMutation({
    mutationFn: async () => api.delete(`/oggetti/${tipo}/records/${id}`),
    onSuccess: () => {
      toast.success(t('objects.deleted'))
      qc.invalidateQueries({ queryKey: ['oggetto-query', tipo] })
      navigate({ to: '/objects/$name', params: { name } })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const controlloConsegna = useMutation({
    mutationFn: async () =>
      api.post(`/email/attivita/${id}/controlla-consegna`),
    onSuccess: async () => {
      setProgrammaControllo(false)
      toast.success(t('outlookDeliveryCheck.queued'))
      await qc.invalidateQueries({ queryKey: ['record-oggetto', tipo, id] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  if (metaError || recordError)
    return (
      <p role='alert'>
        {t('objects.notAvailable', {
          error: errorMessage(metaError ?? recordError),
        })}
      </p>
    )
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <div className={testataScheda}>
          <div className={titoloScheda}>
            <p className='text-sm text-muted-foreground'>
              <Link
                to='/objects/$name'
                params={{ name }}
                className='hover:underline'
              >
                {meta?.oggetto.plurale ?? t('objects.title')}
              </Link>{' '}
              / #{record?.id ?? id}
            </p>
            <h1 className='flex items-center gap-2 text-[1.85rem] leading-[1.08] font-semibold tracking-[-0.035em] text-balance'>
              <Boxes className='size-6 text-muted-foreground' aria-hidden />
              {record?.titolo ?? t('common.record')}
            </h1>
            <p className='text-muted-foreground'>
              {meta?.oggetto.nome ?? t('objects.customRecord')}
            </p>
          </div>
          <div className={barraScheda}>
            <AzioniRecordButtons tipo='oggetto' id={id} oggettoId={tipo} />
            {meta?.oggetto.name === 'attivita' &&
              record?.campi.tipo === 'Email' &&
              ['Inviata', 'Bozza in Outlook'].includes(
                String(record.campi.stato ?? '')
              ) && (
                <>
                  <Button
                    variant='outline'
                    size='sm'
                    onClick={() => setProgrammaControllo(true)}
                  >
                    <MailCheck /> {t('outlookDeliveryCheck.action')}
                  </Button>
                  <ConfirmDialog
                    open={programmaControllo}
                    onOpenChange={setProgrammaControllo}
                    title={t('outlookDeliveryCheck.title')}
                    desc={t('outlookDeliveryCheck.confirm')}
                    confirmText={t('outlookDeliveryCheck.schedule')}
                    isLoading={controlloConsegna.isPending}
                    handleConfirm={() => controlloConsegna.mutate()}
                  />
                </>
              )}
            <Button
              variant='outline'
              size='sm'
              onClick={() => setCondividi(true)}
            >
              <Share2 /> {t('sharing.share')}
            </Button>
            {tipo > 0 && (
              <CondividiDialog
                open={condividi}
                onOpenChange={setCondividi}
                entita='oggetto'
                base={`/oggetti/${tipo}/records/${id}`}
                id={id}
              />
            )}
            <Button
              variant='outline'
              size='sm'
              onClick={() => setElimina(true)}
            >
              <Trash2 /> {t('common.delete')}
            </Button>
            <ConfirmDialog
              open={elimina}
              onOpenChange={setElimina}
              title={t('common.delete')}
              desc={t('objects.deleteConfirm')}
              confirmText={t('common.delete')}
              destructive
              isLoading={remove.isPending}
              handleConfirm={() => remove.mutate()}
            />
          </div>
        </div>
        {record && meta && (
          <Tabs defaultValue='dati'>
            <TabsList className='h-auto flex-wrap'>
              <TabsTrigger value='dati'>{t('common.data')}</TabsTrigger>
              {relazioniTab.map((group) => (
                <TabsTrigger key={group.key} value={group.key}>
                  {group.label}
                </TabsTrigger>
              ))}
              <TabsTrigger value='storico'>{t('common.history')}</TabsTrigger>
            </TabsList>
            <TabsContent value='dati' className='grid gap-4'>
              <PannelloScheda
                titolo={t('objects.dataFor', {
                  name: meta.oggetto.nome.toLowerCase(),
                })}
                azioni={
                  <Button
                    variant='outline'
                    size='sm'
                    onClick={() => setEdit(!edit)}
                  >
                    <Pencil />{' '}
                    {edit ? t('objects.editClose') : t('common.edit')}
                  </Button>
                }
              >
                {edit ? (
                  <CampiForm
                    sezioni={sezioniRecord}
                    valori={toForm(record)}
                    onCancel={() => setEdit(false)}
                    onSubmit={async (changed) => {
                      try {
                        await api.put(`/oggetti/${tipo}/records/${id}`, {
                          campi: {
                            ...Object.fromEntries(
                              Object.entries(record.campi).filter(([k]) =>
                                meta.campi.some((c) => c.name === k)
                              )
                            ),
                            ...changed,
                          },
                          version: record.version,
                        })
                        await qc.invalidateQueries({
                          queryKey: ['record-oggetto', tipo, id],
                        })
                        await qc.invalidateQueries({
                          queryKey: ['oggetto-query', tipo],
                        })
                        await qc.invalidateQueries({
                          queryKey: ['calcolati-oggetto', tipo, id],
                        })
                        await qc.invalidateQueries({
                          queryKey: [
                            'storico',
                            `/oggetti/${tipo}/records/${id}/storico`,
                          ],
                        })
                        setEdit(false)
                        toast.success(t('objects.updated'))
                      } catch (e) {
                        // I conflitti di unicità si mostrano sotto il campo, col link al record esistente.
                        if (Object.keys(fieldErrors(e)).length === 0)
                          toast.error(errorMessage(e))
                        throw e
                      }
                    }}
                  >
                    <RelazioniCard
                      tipo='oggetto'
                      oggettoId={tipo}
                      id={id}
                      version={record.version}
                      mode='edit'
                      onVersionChange={aggiornaVersione}
                    />
                  </CampiForm>
                ) : (
                  <>
                    <Riepilogo
                      htmlKeys={
                        meta.oggetto.name === 'attivita'
                          ? ['corpoHtml']
                          : undefined
                      }
                      collapsedKeys={
                        meta.oggetto.name === 'attivita' &&
                        record.campi.tipo === 'Email' &&
                        typeof record.campi.corpoHtml === 'string' &&
                        record.campi.corpoHtml.trim()
                          ? ['corpoTesto']
                          : undefined
                      }
                      sezioni={sezioniRecord}
                      valori={Object.fromEntries(
                        meta.campi.map((c) => [
                          c.name,
                          testoValore(c.tipo, record.campi[c.name]),
                        ])
                      )}
                    />
                    <RelazioniCard
                      tipo='oggetto'
                      oggettoId={tipo}
                      id={id}
                      mode='read'
                    />
                  </>
                )}
              </PannelloScheda>
              {relazioniScheda.map((group) => (
                <div key={group.key} className='grid gap-4'>
                  <RelazioniGriglia
                    targetTipo='oggetto'
                    targetOggettoId={tipo}
                    targetId={id}
                    group={group}
                  />
                </div>
              ))}
              {!!calcolati?.righe.length && (
                <PannelloScheda titolo={t('objects.calculatedFields')}>
                  <CampiScheda>
                    {calcolati.righe.map((x) => (
                      <CampoScheda key={x.chiave} etichetta={x.etichetta}>
                        {x.valore === null ? '—' : String(x.valore)}
                      </CampoScheda>
                    ))}
                  </CampiScheda>
                </PannelloScheda>
              )}
              <PannelloScheda titolo={t('common.record')}>
                <CampiScheda>
                  <CampoScheda etichetta={t('objects.recordId')} mono>
                    #{record.id}
                  </CampoScheda>
                  <AuditBox audit={record} />
                </CampiScheda>
              </PannelloScheda>
            </TabsContent>
            {relazioniTab.map((group) => (
              <TabsContent key={group.key} value={group.key}>
                <RelazioniGriglia
                  targetTipo='oggetto'
                  targetOggettoId={tipo}
                  targetId={id}
                  group={group}
                />
              </TabsContent>
            ))}
            <TabsContent value='storico'>
              <Storico url={`/oggetti/${tipo}/records/${id}/storico`} />
            </TabsContent>
          </Tabs>
        )}
      </Main>
    </>
  )
}

/**
 * Pulsante che apre la creazione di un record custom con una relazione in uscita già compilata
 * (es. «Nuova attività» dalla scheda di un'Azienda). `precompilate`: chiave della relazione → id del record aperto.
 */
export function NuovoRecordButton({
  name,
  precompilate,
  label,
}: {
  name: string
  precompilate: Record<string, number>
  label: string
}) {
  const [aperto, setAperto] = useState(false)
  const { data } = useOggettoByName(name)
  if (!data) return null
  return (
    <>
      <Button variant='outline' size='sm' onClick={() => setAperto(true)}>
        <Plus />
        {label}
      </Button>
      {aperto && (
        <NuovoRecordDialog
          open
          onOpenChange={setAperto}
          tipo={data.oggetto.id}
          name={data.oggetto.name}
          nome={data.oggetto.nome}
          campi={data.campi}
          precompilate={precompilate}
        />
      )}
    </>
  )
}

/**
 * Creazione di un record custom in dialogo (come «Nuovo contatto» in Aziende):
 * campi del record + relazioni in uscita opzionali.
 */
function NuovoRecordDialog({
  open,
  onOpenChange,
  tipo,
  name,
  nome,
  campi,
  precompilate = {},
}: {
  open: boolean
  onOpenChange: (o: boolean) => void
  tipo: number
  name: string
  nome: string
  campi: Campo[]
  precompilate?: Record<string, number>
}) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const { data: layoutOggetto } = useLayoutUtente(name)
  const sezioniNuovo = useMemo(
    () =>
      disponiSezioni(
        [{ titolo: t('objects.recordFields'), campi: descrittori(campi) }],
        layoutOggetto,
        t('objectManager.layoutAltriCampi')
      ),
    [campi, layoutOggetto, t]
  )
  const { data: definitions = [] } = useSchemaRelazioni('oggetto', tipo)
  const outgoing = definitions.filter(
    (d) => d.sorgenteTipo === 'oggetto' && d.sorgenteOggettoId === tipo
  )
  const [relazioni, setRelazioni] = useState<Record<number, number | null>>({})
  // Il valore scelto dall'utente vince sul precompilato; il precompilato vale finché non viene toccato.
  const valoreRelazione = (d: DefRelazione) =>
    d.id in relazioni ? relazioni[d.id] : (precompilate[d.name] ?? null)
  const [saving, setSaving] = useState(false)
  const predefiniti = useMemo(
    () =>
      Object.fromEntries(
        campi
          .filter((f) => f.default)
          .map((f) => [f.name, risolviDefault(f.tipo, f.default!)])
      ) as Record<string, string>,
    [campi]
  )
  const salva = async (tocc: Record<string, string | null>) => {
    setSaving(true)
    try {
      // Il form invia solo i campi toccati: i default rimasti tali vanno aggiunti qui.
      const conDefault = Object.fromEntries(
        Object.entries({ ...predefiniti, ...tocc }).filter(
          ([, v]) => v !== null && v !== ''
        )
      )
      const response = await api.post<RecordCustom>(
        `/oggetti/${tipo}/records`,
        {
          campi: conDefault,
          relazioni: Object.fromEntries(
            outgoing.map((d) => [d.id, valoreRelazione(d)])
          ),
        }
      )
      toast.success(t('objects.created'))
      qc.invalidateQueries({ queryKey: ['oggetto-query', tipo] })
      onOpenChange(false)
      navigate({
        to: '/objects/$name/$id',
        params: { name, id: String(response.data.id) },
      })
    } catch (e) {
      // I conflitti di unicità si mostrano sotto il campo, col link al record esistente.
      if (Object.keys(fieldErrors(e)).length === 0) toast.error(errorMessage(e))
      throw e
    } finally {
      setSaving(false)
    }
  }
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className='max-h-[90svh] overflow-y-auto sm:max-w-2xl'>
        <DialogHeader>
          <DialogTitle>
            {t('objects.newRecord', { name: nome.toLowerCase() })}
          </DialogTitle>
          <DialogDescription>{t('objects.newDescription')}</DialogDescription>
        </DialogHeader>
        <div className='grid gap-6'>
          {outgoing.length > 0 && (
            <fieldset disabled={saving} className='grid gap-4 sm:grid-cols-2'>
              <legend className='mb-3 text-sm font-semibold'>
                {t('objects.relationships')}
              </legend>
              {outgoing.map((d: DefRelazione) => (
                <RelazioneInput
                  key={d.id}
                  def={d}
                  value={valoreRelazione(d)}
                  onChange={(n) => setRelazioni((p) => ({ ...p, [d.id]: n }))}
                />
              ))}
            </fieldset>
          )}
          <CampiForm
            idPrefix={`nuovo-${name}`}
            sezioni={sezioniNuovo}
            valori={predefiniti}
            onSubmit={salva}
            onCancel={() => onOpenChange(false)}
            submitLabel={t('objects.create')}
          />
        </div>
      </DialogContent>
    </Dialog>
  )
}

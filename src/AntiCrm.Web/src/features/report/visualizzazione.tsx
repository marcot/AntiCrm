import { useEffect, useState } from 'react'
import { AxiosError } from 'axios'
import { keepPreviousData, useQueries, useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  ArrowLeft,
  ChartColumnIncreasing,
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
  Download,
  ArrowDown,
  ArrowUp,
  ArrowUpDown,
  Eye,
  FilePenLine,
  RefreshCw,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe } from '@/stores/auth-store'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { rotteRecord } from '@/lib/record-routes'
import { dateLiteralLabel, isDateLiteral } from '@/features/entita/date-literals'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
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
import {
  Tooltip,
  TooltipContent,
  TooltipTrigger,
} from '@/components/ui/tooltip'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/layout/page-header'
import { useTitoloPagina } from '@/hooks/use-titolo-pagina'
import { haMisura, numeroColonneReport, reportKey, usaFiltriInOr, useReportCatalog, useSavedReport, type Ordine, type ReportColumn, type ReportResult } from './api'
import { nodeOption, nodiDefinizione } from './nodi'
import { registraVisita } from './visite'
import { ConvertiInVista } from './converti-in-vista'
import type { Colonna } from '@/features/oggetti/api'

/**
 * Ordinamento del backend per una colonna della griglia. Un campo (anche raggruppato) si ordina per istanza e campo;
 * una misura di un report aggregato per indice (la colonna ha campo «m{n}» e istanza «misura»).
 */
function ordineDiColonna(column: ReportColumn): Ordine {
  const misura = /^m(\d+)$/.exec(column.campo)
  return column.istanza === 'misura' && misura
    ? { misura: Number(misura[1]), desc: false }
    : { istanza: column.istanza, campo: column.campo, desc: false }
}

function stessoOrdine(a: Ordine, b: Ordine): boolean {
  return haMisura(a) || haMisura(b)
    ? a.misura === b.misura
    : a.istanza === b.istanza && a.campo === b.campo
}

const DEFAULT_PAGE_SIZE = 50
const PAGE_SIZES = [25, 50, 100, 200] as const
const formats = ['csv', 'xlsx', 'pdf'] as const

type ExportFormat = (typeof formats)[number]

async function exportErrorMessage(error: unknown) {
  if (error instanceof AxiosError && error.response?.data instanceof Blob) {
    try {
      const payload = JSON.parse(await error.response.data.text()) as {
        message?: string
      }
      if (payload.message) return payload.message
    } catch {
      // Mantieni il messaggio generico se la risposta non è JSON.
    }
  }
  return errorMessage(error)
}

/** Come nelle liste: le date in formato italiano, con l'ora solo se il valore ne ha una. */
function cellValue(value: string | number | null, tipo?: string) {
  if (value === null || value === '')
    return <span className='text-muted-foreground'>—</span>
  if (typeof value === 'number') return formatNumero(value)
  // SQLite restituisce «2026-10-16 07:25:03.153466»: con la T è un istante ISO valido in ogni browser.
  if (tipo === 'Data' || tipo === 'DataOra')
    return formatDataOra(value.replace(' ', 'T'))
  return value
}

/** Ragione sociale e Nome sono link alla scheda del record, se il report lo conosce. */
function cellaReport(
  colonna: ReportColumn | undefined,
  value: string | number | null,
  ids: Record<string, number> | undefined
) {
  const id =
    colonna?.ancora && value !== null && value !== ''
      ? ids?.[colonna.chiaveAncora ?? colonna.istanza]
      : undefined
  if (!id) return cellValue(value, colonna?.tipo)
  return (
    <Link
      to={
        colonna?.ancora === 'Azienda'
          ? rotteRecord.Azienda
          : rotteRecord.Contatto
      }
      params={{ id: String(id) }}
      className='font-medium text-primary underline-offset-2 hover:underline'
    >
      {cellValue(value, colonna?.tipo)}
    </Link>
  )
}

export function ReportVisualizzazionePage({ id }: { id: string }) {
  const reportId = Number(id)
  const invalidId = !Number.isInteger(reportId) || reportId <= 0
  const me = useMe()
  const { t } = useI18n()
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(DEFAULT_PAGE_SIZE)
  const [exporting, setExporting] = useState<ExportFormat | null>(null)
  // Ordinamento scelto cliccando un'intestazione: vale per l'anteprima, non cambia il report salvato.
  const [ordineTabella, setOrdineTabella] = useState<Ordine | null>(null)
  const detailQuery = useSavedReport(invalidId ? null : reportId)
  const report = detailQuery.data

  useTitoloPagina(report?.nome)

  const meId = me?.id
  useEffect(() => {
    if (!invalidId && report) registraVisita(meId, reportId)
  }, [invalidId, report, meId, reportId])

  const catalogQuery = useReportCatalog()
  const catalog = catalogQuery.data

  const definition = report?.definizione
  // Le colonne dell'oggetto principale non hanno prefisso; quelle dei join mostrano l'origine: «Azienda · Ragione sociale».
  const etichetteJoin = definition
    ? Object.fromEntries(
        nodiDefinizione(definition.radice, definition.join, catalog?.relazioni ?? [])
          .filter(({ id }) => id !== 'radice')
          .map(({ id, node }) => [id, nodeOption(node, catalog?.oggetti ?? [], t)])
      )
    : {}
  // Etichette dei campi usati nei filtri: i filtri possono riguardare campi che non sono tra le colonne mostrate.
  const nodiFiltri = definition
    ? nodiDefinizione(definition.radice, definition.join, catalog?.relazioni ?? []).filter(({ id }) =>
        definition.filtri.some((f) => f.istanza === id)
      )
    : []
  const campiFiltri = useQueries({
    queries: nodiFiltri.map(({ node }) => ({
      queryKey: ['report-fields', reportKey(node)],
      queryFn: async () =>
        (
          await api.get<Colonna[]>(
            node.tipo === 'oggetto'
              ? `/oggetti/${node.oggettoId}/catalogo`
              : `/catalogo/${node.tipo === 'azienda' ? 'Azienda' : 'Contatto'}`
          )
        ).data,
    })),
  })
  const etichettaCampo = (istanza: string, campo: string) => {
    const i = nodiFiltri.findIndex((n) => n.id === istanza)
    const etichetta = (campiFiltri[i]?.data as Colonna[] | undefined)?.find((c) => c.key === campo)?.label ?? campo
    const origine = etichetteJoin[istanza]
    return origine ? `${origine} · ${etichetta}` : etichetta
  }
  const definizioneAnteprima = definition && ordineTabella
    ? { ...definition, ordinamento: [ordineTabella] }
    : definition
  const previewQuery = useQuery({
    queryKey: [
      'report-preview',
      reportId,
      report?.updatedAt,
      definizioneAnteprima,
      page,
      pageSize,
    ],
    queryFn: async () =>
      (
        await api.post<ReportResult>('/report/anteprima', {
          definizione: definizioneAnteprima!,
          pagina: page,
          perPagina: pageSize,
        })
      ).data,
    enabled: !!definition,
    placeholderData: keepPreviousData,
  })

  /** Primo clic crescente, secondo decrescente, terzo torna all'ordinamento salvato. */
  const cliccaIntestazione = (column: ReportColumn) => {
    const base = ordineDiColonna(column)
    const stessa = !!ordineTabella && stessoOrdine(ordineTabella, base)
    setOrdineTabella(
      !stessa ? base
        : !ordineTabella?.desc ? { ...base, desc: true }
        : null
    )
    setPage(1)
  }

  const download = async (format: ExportFormat) => {
    if (!report) return
    setExporting(format)
    try {
      const response = await api.post(
        `/report/${report.id}/export?format=${format}`,
        {},
        { responseType: 'blob' }
      )
      const url = URL.createObjectURL(response.data as Blob)
      const link = document.createElement('a')
      link.href = url
      link.download = `${report.nome || 'report'}.${format}`
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (error) {
      toast.error(await exportErrorMessage(error))
    } finally {
      setExporting(null)
    }
  }

  if (invalidId) return <ViewError message={t('report.invalid')} />
  if (detailQuery.isLoading) return <ViewLoading />
  if (detailQuery.error)
    return <ViewError message={errorMessage(detailQuery.error)} />
  if (!report) return <ViewError message={t('report.notFound')} />

  const preview = previewQuery.data
  const total = preview?.total ?? 0
  const totalPages = Math.max(1, Math.ceil(total / pageSize))
  const mio = report.ownerId === me?.id
  const pdfColumnsLimit = numeroColonneReport(report.definizione) > 8
  const pdfRowsLimit = !!preview && preview.total > 300
  const pdfUnavailable = pdfColumnsLimit || pdfRowsLimit

  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-7 [&>*]:min-w-0'>
        <div className='flex flex-wrap items-start justify-between gap-4'>
          <div className='grid gap-2'>
            <Link
              to='/report'
              className='flex w-fit items-center gap-1.5 text-sm text-muted-foreground transition-colors hover:text-foreground'
            >
              <ArrowLeft className='size-4' aria-hidden />
              {t('report.all')}
            </Link>
            <div className='flex flex-wrap items-start gap-3'>
              <span className='mt-0.5 flex size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-accent-foreground'>
                <ChartColumnIncreasing className='size-5' aria-hidden />
              </span>
              <div>
                <h1 className='text-[1.85rem] leading-[1.08] font-semibold tracking-[-0.035em] text-balance'>
                  {report.nome}
                </h1>
                <div className='mt-2 flex flex-wrap items-center gap-2'>
                  <Badge variant={mio ? 'secondary' : 'outline'}>
                    {mio
                      ? report.condiviso
                        ? t('report.yoursShared')
                        : t('report.yoursPrivate')
                      : t('report.sharedOthers')}
                  </Badge>
                  <span className='text-sm text-muted-foreground'>
                    {t('report.visualization')}
                  </span>
                </div>
              </div>
            </div>
          </div>
          <div className='flex flex-wrap items-center gap-2'>
            <ConvertiInVista report={report} />
            <Button variant='outline' asChild>
              <Link to='/report/design/$id' params={{ id: String(report.id) }}>
                <FilePenLine />
                {t('report.designReport')}
              </Link>
            </Button>
          </div>
        </div>

        <section className='rounded-lg border border-border bg-card px-5 py-4' aria-label={t('report.appliedFilters')}>
            <h2 className='font-semibold'>{t('report.appliedFilters')}</h2>
            <dl className='mt-3 grid gap-3 border-b pb-3 sm:grid-cols-2'>
              <div>
                <dt className='text-xs text-muted-foreground'>{t('report.origin')}</dt>
                <dd className='mt-1 font-medium'>
                  {nodeOption(report.definizione.radice, catalog?.oggetti ?? [], t)}
                </dd>
              </div>
              <div>
                <dt className='text-xs text-muted-foreground'>{t('report.recordsCount')}</dt>
                <dd className='mt-1 font-medium tabular-nums'>{preview ? formatNumero(total) : '…'}</dd>
              </div>
            </dl>
            {report.definizione.filtri.length > 0 && <>
            <p className='mt-1 text-sm text-muted-foreground'>
              {t(usaFiltriInOr(report.definizione.filtri) ? 'report.appliedFiltersIntroLogic' : 'report.appliedFiltersIntro')}
            </p>
            <ul className='mt-3 grid gap-1.5 text-sm'>
              {report.definizione.filtri.map((f, i) => (
                <li key={i} className='flex gap-2'>
                  <span className='text-muted-foreground' aria-hidden>•</span>
                  <span>
                    <span className='font-medium'>{etichettaCampo(f.istanza, f.campo)}</span>{' '}
                    {t(`report.opPhrase.${f.op}`)}
                    {!['isEmpty', 'isNotEmpty'].includes(f.op) && (
                      <>
                        {' '}
                        <span className='font-medium'>
                          «{isDateLiteral(f.valore) ? dateLiteralLabel(f.valore, t) : f.valore}»
                        </span>
                      </>
                    )}
                    {i < report.definizione.filtri.length - 1 && (
                      <span className='text-muted-foreground'>
                        {' '}
                        {t(`report.logicPhrase.${report.definizione.filtri[i + 1]!.logica === 'or' ? 'or' : 'and'}`)}
                      </span>
                    )}
                  </span>
                </li>
              ))}
            </ul>
            </>}
        </section>

        <section
          className='overflow-hidden rounded-lg border border-border bg-card'
          aria-label={t('report.reportResults')}
        >
          <div className='flex flex-col gap-4 border-b bg-muted/20 px-5 py-4 lg:flex-row lg:items-center lg:justify-between'>
            <div className='flex items-start gap-3'>
              <span className='mt-0.5 flex size-8 shrink-0 items-center justify-center rounded-md bg-background text-primary ring-1 ring-border'>
                <Eye className='size-4' aria-hidden />
              </span>
              <div>
                <h2 className='font-semibold'>{t('report.results')}</h2>
                <p className='mt-1 text-sm text-muted-foreground'>
                  {preview
                    ? t('report.rowsProduced', { count: preview.total })
                    : t('report.loadingVisualization')}
                  {report.definizione.join.some((join) => join.inversa) &&
                    ` · ${t('report.oneToManyRepeat')}`}
                </p>
              </div>
            </div>
            <div className='flex flex-col items-start gap-2 lg:items-end'>
              <div className='flex flex-wrap gap-2'>
                <Button
                  variant='outline'
                  size='sm'
                  onClick={() => void previewQuery.refetch()}
                  disabled={!definition || previewQuery.isFetching}
                >
                  <RefreshCw className={previewQuery.isFetching ? 'animate-spin' : undefined} />
                  {t('common.refresh')}
                </Button>
                {formats.map((format) => {
                  const disabled = format === 'pdf' && pdfUnavailable
                  const bottone = (
                    <Button
                      variant='outline'
                      size='sm'
                      disabled={disabled || exporting !== null}
                      onClick={() => void download(format)}
                    >
                      <Download />
                      {exporting === format
                        ? t('objects.exporting')
                        : format.toUpperCase()}
                    </Button>
                  )
                  if (!disabled) return <span key={format}>{bottone}</span>
                  // Un bottone disabilitato non riceve puntatore e focus: il tooltip sta sullo span che lo avvolge.
                  return (
                    <Tooltip key={format}>
                      <TooltipTrigger asChild>
                        <span tabIndex={0} className='inline-flex rounded-md'>
                          {bottone}
                        </span>
                      </TooltipTrigger>
                      <TooltipContent className='max-w-xs'>
                        <p className='font-medium'>
                          {t('report.pdfUnavailable')}
                        </p>
                        {pdfRowsLimit && (
                          <p>
                            {t('report.pdfRowsLimit', {
                              count: formatNumero(preview?.total ?? 0),
                            })}
                          </p>
                        )}
                        {pdfColumnsLimit && (
                          <p>
                            {t('report.pdfLimit', {
                              count: numeroColonneReport(report.definizione),
                            })}
                          </p>
                        )}
                      </TooltipContent>
                    </Tooltip>
                  )
                })}
              </div>
            </div>
          </div>

          {previewQuery.error && (
            <div className='p-5'>
              <Alert variant='destructive'>
                <AlertDescription>
                  {t('report.loadResultsError', {
                    error: errorMessage(previewQuery.error),
                  })}
                </AlertDescription>
              </Alert>
            </div>
          )}

          {previewQuery.isLoading && (
            <div className='grid gap-3 p-5'>
              <Skeleton className='h-8 w-full' />
              <Skeleton className='h-8 w-full' />
              <Skeleton className='h-8 w-11/12' />
              <Skeleton className='h-8 w-10/12' />
            </div>
          )}

          {preview && !previewQuery.error && (
            <>
              {ordineTabella && (
                <div className='flex items-center justify-end border-b px-5 py-2 text-sm'>
                  <Button variant='ghost' size='sm' onClick={() => { setOrdineTabella(null); setPage(1) }}>
                    {t('report.sortRestore')}
                  </Button>
                </div>
              )}
              <div className='overflow-x-auto' data-slot='table-container'>
                <Table>
                  <TableHeader>
                    <TableRow>
                      {preview.colonne.map((column, index) => {
                        const attivo = !!ordineTabella && stessoOrdine(ordineTabella, ordineDiColonna(column))
                        const Icona = !attivo ? ArrowUpDown : ordineTabella?.desc ? ArrowDown : ArrowUp
                        const origine = column.istanza === 'radice' || column.istanza === 'misura' ? undefined : (etichetteJoin[column.istanza] ?? column.istanza)
                        const etichetta = origine ? `${origine} · ${column.etichetta}` : column.etichetta
                        return (
                          <TableHead
                            scope='col'
                            key={index}
                            aria-sort={!attivo ? undefined : ordineTabella?.desc ? 'descending' : 'ascending'}
                            className='h-11 bg-muted/10 px-4 text-xs font-semibold tracking-wide whitespace-nowrap'
                          >
                            <button
                              type='button'
                              className='inline-flex items-center gap-1.5 hover:text-foreground'
                              onClick={() => cliccaIntestazione(column)}
                              aria-label={t('report.sortColumn', { column: etichetta })}
                              title={t('report.sortColumn', { column: etichetta })}
                            >
                              {etichetta}
                              <Icona className={`size-3.5 ${attivo ? '' : 'text-muted-foreground'}`} aria-hidden />
                            </button>
                          </TableHead>
                        )
                      })}
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {preview.righe.map((row, index) => (
                      <TableRow key={index}>
                        {row.map((value, columnIndex) => (
                          <TableCell
                            key={columnIndex}
                            className='max-w-72 truncate px-4 py-3'
                          >
                            {cellaReport(
                              preview.colonne[columnIndex],
                              value,
                              preview.idRighe?.[index]
                            )}
                          </TableCell>
                        ))}
                      </TableRow>
                    ))}
                    {preview.righe.length === 0 && (
                      <TableRow>
                        <TableCell
                          colSpan={Math.max(1, preview.colonne.length)}
                          className='py-14 text-center text-muted-foreground'
                        >
                          {t('report.noMatchingRows')}
                        </TableCell>
                      </TableRow>
                    )}
                  </TableBody>
                </Table>
              </div>
              <nav
                className='flex flex-col gap-3 border-t px-5 py-3 text-sm sm:flex-row sm:flex-wrap sm:items-center sm:justify-between'
                aria-label={t('list.pagination')}
              >
                <p className='text-muted-foreground'>
                  {!preview
                    ? t('common.loading')
                    : total === 0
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
                    <span className='hidden sm:inline'>
                      {t('list.rowsPerPage')}
                    </span>
                    <Select
                      value={String(pageSize)}
                      onValueChange={(value) => {
                        setPageSize(Number(value))
                        setPage(1)
                      }}
                    >
                      <SelectTrigger
                        className='h-8 w-20'
                        aria-label={t('list.rowsPerPage')}
                      >
                        <SelectValue />
                      </SelectTrigger>
                      <SelectContent>
                        {PAGE_SIZES.map((size) => (
                          <SelectItem key={size} value={String(size)}>
                            {size}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  </label>
                  <Button
                    variant='outline'
                    size='icon'
                    className='hidden size-8 sm:inline-flex'
                    disabled={!preview || page <= 1 || previewQuery.isFetching}
                    onClick={() => setPage(1)}
                    aria-label={t('list.firstPage')}
                    title={t('list.firstPage')}
                  >
                    <ChevronsLeft />
                  </Button>
                  <Button
                    variant='outline'
                    size='icon'
                    className='size-8'
                    disabled={!preview || page <= 1 || previewQuery.isFetching}
                    onClick={() => setPage((value) => value - 1)}
                    aria-label={t('list.previousPage')}
                  >
                    <ChevronLeft />
                  </Button>
                  <span className='tabular-nums'>
                    {page} / {totalPages}
                  </span>
                  <Button
                    variant='outline'
                    size='icon'
                    className='size-8'
                    disabled={
                      !preview || page >= totalPages || previewQuery.isFetching
                    }
                    onClick={() => setPage((value) => value + 1)}
                    aria-label={t('list.nextPage')}
                  >
                    <ChevronRight />
                  </Button>
                  <Button
                    variant='outline'
                    size='icon'
                    className='hidden size-8 sm:inline-flex'
                    disabled={
                      !preview || page >= totalPages || previewQuery.isFetching
                    }
                    onClick={() => setPage(totalPages)}
                    aria-label={t('list.lastPage')}
                    title={t('list.lastPage')}
                  >
                    <ChevronsRight />
                  </Button>
                </div>
              </nav>
            </>
          )}

          <p className='border-t px-5 py-3 text-xs text-muted-foreground'>
            {t('report.exportLimits')}
          </p>
        </section>
      </Main>
    </>
  )
}

function ViewLoading() {
  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-6'>
        <Skeleton className='h-5 w-32' />
        <div className='flex items-center gap-3'>
          <Skeleton className='size-10 rounded-xl' />
          <Skeleton className='h-10 w-2/3' />
        </div>
        <Skeleton className='h-20 w-full rounded-xl' />
        <Skeleton className='h-96 w-full rounded-xl' />
      </Main>
    </>
  )
}

function ViewError({ message }: { message: string }) {
  const { t } = useI18n()
  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-6'>
        <Alert variant='destructive'>
          <AlertDescription>{message}</AlertDescription>
        </Alert>
        <Link to='/report' className='text-sm text-primary hover:underline'>
          {t('report.back')}
        </Link>
      </Main>
    </>
  )
}

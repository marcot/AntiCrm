import { useMemo, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import { useI18n } from '@/i18n/provider'
import {
  ChartColumnIncreasing,
  Copy,
  Eye,
  FilePenLine,
  Plus,
  Search,
  Share2,
} from 'lucide-react'
import { useMe } from '@/stores/auth-store'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { Main } from '@/components/layout/main'
import { ActionTooltip } from '@/components/action-tooltip'
import { PulsanteEsporta, PulsanteImporta } from '@/components/portabilita-pulsanti'
import { PageHeader } from '@/components/layout/page-header'
import { useSavedReports, type SavedReport } from './api'
import { leggiVisite } from './visite'

export function ReportElencoPage() {
  const me = useMe()
  const { t } = useI18n()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const [duplicando, setDuplicando] = useState<number | null>(null)

  // La copia è sempre un report privato di chi duplica, anche se l'originale è condiviso o di un altro utente.
  const duplica = async (id: number) => {
    setDuplicando(id)
    try {
      const originale = (await api.get<SavedReport>(`/report/${id}`)).data
      const copia = (
        await api.post<SavedReport>('/report', {
          nome: t('report.copyName', { name: originale.nome }),
          condiviso: false,
          definizione: originale.definizione,
        })
      ).data
      await qc.invalidateQueries({ queryKey: ['report-salvati'] })
      toast.success(t('report.duplicated', { name: copia.nome }))
    } catch (error) {
      toast.error(errorMessage(error))
    } finally {
      setDuplicando(null)
    }
  }
  const reportsQuery = useSavedReports()
  const tutti = reportsQuery.data
  const [ricerca, setRicerca] = useState('')
  // Ordine: ultimo visitato, poi ultimo aggiornato; la ricerca filtra per nome.
  const reports = useMemo(() => {
    const visite = leggiVisite(me?.id)
    const q = ricerca.trim().toLowerCase()
    const ts = (v: string | null) => (v ? Date.parse(v) || 0 : 0)
    return (tutti ?? [])
      .filter((r) => !q || r.nome.toLowerCase().includes(q))
      .sort(
        (a, b) =>
          (visite[String(b.id)] ?? 0) - (visite[String(a.id)] ?? 0) ||
          ts(b.updatedAt ?? b.createdAt) - ts(a.updatedAt ?? a.createdAt)
      )
  }, [tutti, ricerca, me?.id])
  const totale = tutti?.length ?? 0

  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-7 [&>*]:min-w-0'>
        <div className='flex flex-wrap items-start justify-between gap-4'>
          <div>
            <h1 className='text-[1.85rem] leading-[1.08] font-semibold tracking-[-0.035em] text-balance'>
              {t('nav.report')}
            </h1>
            <p className='mt-1 max-w-2xl text-sm text-muted-foreground'>
              {t('report.listDescription')}
            </p>
          </div>
          <div className='flex flex-wrap items-center gap-2'>
            <PulsanteImporta
              url='/report/importa'
              onImportato={(id) => navigate({ to: '/report/design/$id', params: { id: String(id) } })}
            />
            <Button asChild>
              <Link to='/report/design/$id' params={{ id: 'nuovo' }}>
                <Plus />
                {t('report.new')}
              </Link>
            </Button>
          </div>
        </div>

        <div className='grid gap-5 xl:grid-cols-[minmax(0,1fr)_18rem]'>
          <section className='min-w-0 overflow-hidden rounded-lg border border-border bg-card'>
            <div className='flex flex-wrap items-center justify-between gap-3 border-b border-border bg-table-header px-5 py-4'>
              <div>
                <h2 className='font-semibold'>{t('report.available')}</h2>
                <p className='mt-1 text-sm text-muted-foreground'>
                  {reports.length === 1
                    ? t('report.accessibleOne')
                    : t('report.accessibleMany', { count: reports.length })}
                </p>
              </div>
            </div>

            {totale > 0 && (
              <div className='border-b border-border px-5 py-3'>
                <div className='relative max-w-sm'>
                  <Search
                    className='pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground'
                    aria-hidden
                  />
                  <Input
                    type='search'
                    value={ricerca}
                    onChange={(e) => setRicerca(e.target.value)}
                    placeholder={t('report.searchPlaceholder')}
                    aria-label={t('report.searchPlaceholder')}
                    className='pl-9'
                  />
                </div>
              </div>
            )}

            {reportsQuery.isLoading && (
              <div className='grid gap-0 divide-y'>
                {[1, 2, 3].map((row) => (
                  <div key={row} className='grid gap-3 px-5 py-5'>
                    <Skeleton className='h-5 w-1/3' />
                    <Skeleton className='h-4 w-2/3' />
                  </div>
                ))}
              </div>
            )}

            {reportsQuery.error && (
              <div className='p-5'>
                <Alert variant='destructive'>
                  <AlertDescription>
                    Non è stato possibile caricare i report:{' '}
                    {errorMessage(reportsQuery.error)}
                  </AlertDescription>
                </Alert>
              </div>
            )}

            {!reportsQuery.isLoading &&
              !reportsQuery.error &&
              totale === 0 && (
                <div className='grid justify-items-start gap-3 px-5 py-12 sm:px-8'>
                  <span className='flex size-11 items-center justify-center rounded-xl bg-accent text-accent-foreground'>
                    <ChartColumnIncreasing className='size-5' aria-hidden />
                  </span>
                  <div>
                    <h3 className='font-semibold'>{t('report.noSaved')}</h3>
                    <p className='mt-1 max-w-md text-sm leading-6 text-muted-foreground'>
                      {t('report.emptyDescription')}
                    </p>
                  </div>
                  <Button asChild>
                    <Link to='/report/design/$id' params={{ id: 'nuovo' }}>
                      <Plus />
                      {t('report.createFirst')}
                    </Link>
                  </Button>
                </div>
              )}

            {!reportsQuery.isLoading &&
              !reportsQuery.error &&
              totale > 0 &&
              reports.length === 0 && (
                <p className='px-5 py-8 text-sm text-muted-foreground'>
                  {t('report.noResults')}
                </p>
              )}

            {!reportsQuery.isLoading &&
              !reportsQuery.error &&
              reports.length > 0 && (
                <ul className='divide-y'>
                  {reports.map((report) => {
                    const mio = report.ownerId === me?.id
                    return (
                      <li
                        key={report.id}
                        className='flex flex-col gap-4 px-5 py-5 transition-colors hover:bg-muted/20 lg:flex-row lg:items-center lg:justify-between'
                      >
                        <div className='flex min-w-0 items-start gap-3'>
                          <span className='mt-0.5 flex size-9 shrink-0 items-center justify-center rounded-lg bg-accent text-accent-foreground'>
                            <ChartColumnIncreasing
                              className='size-4'
                              aria-hidden
                            />
                          </span>
                          <div className='min-w-0'>
                            <Link
                              to='/report/$id'
                              params={{ id: String(report.id) }}
                              className='block truncate font-medium text-foreground underline-offset-4 hover:text-primary hover:underline'
                            >
                              {report.nome}
                            </Link>
                            <div className='mt-1.5 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground'>
                              <Badge
                                variant={mio ? 'secondary' : 'outline'}
                                className='font-normal'
                              >
                                {mio
                                  ? report.condiviso
                                    ? t('report.yoursShared')
                                    : t('report.yoursPrivate')
                                  : t('report.sharedOthers')}
                              </Badge>
                              {report.updatedAt && (
                                <span>
                                  {t('report.updatedOn', {
                                    date: formatDataOra(report.updatedAt),
                                  })}
                                </span>
                              )}
                            </div>
                          </div>
                        </div>
                        <div className='flex flex-wrap items-center gap-2 lg:shrink-0'>
                          <ActionTooltip label={`${t('report.open')} ${report.nome}`}>
                            <Button variant='outline' size='icon' asChild>
                              <Link
                                to='/report/$id'
                                params={{ id: String(report.id) }}
                                aria-label={`${t('report.open')} ${report.nome}`}
                              >
                                <Eye />
                              </Link>
                            </Button>
                          </ActionTooltip>
                          <PulsanteEsporta url={`/report/${report.id}/esporta`} soloIcona nome={report.nome} />
                          <ActionTooltip label={`${t('report.duplicate')} ${report.nome}`}>
                            <Button
                              variant='ghost'
                              size='icon'
                              disabled={duplicando !== null}
                              onClick={() => void duplica(report.id)}
                              aria-label={`${t('report.duplicate')} ${report.nome}`}
                            >
                              <Copy />
                            </Button>
                          </ActionTooltip>
                          <ActionTooltip label={`${t('report.design')} ${report.nome}`}>
                            <Button variant='ghost' size='icon' asChild>
                              <Link
                                to='/report/design/$id'
                                params={{ id: String(report.id) }}
                                aria-label={`${t('report.design')} ${report.nome}`}
                              >
                                <FilePenLine />
                              </Link>
                            </Button>
                          </ActionTooltip>
                        </div>
                      </li>
                    )
                  })}
                </ul>
              )}
          </section>

          <aside className='grid content-start gap-4'>
            <section className='rounded-lg border border-border bg-card p-4'>
              <h2 className='font-semibold'>{t('report.twoPages')}</h2>
              <p className='mt-1 text-sm leading-6 text-muted-foreground'>
                {t('report.twoPagesDescription')}
              </p>
              <div className='mt-4 grid gap-3 border-t border-border pt-4'>
                <div className='flex items-start gap-3'>
                  <span className='flex size-8 shrink-0 items-center justify-center rounded-md bg-accent text-accent-foreground'>
                    <Eye className='size-4' aria-hidden />
                  </span>
                  <div>
                    <p className='text-sm font-medium'>
                      {t('report.visualization')}
                    </p>
                    <p className='mt-0.5 text-xs leading-5 text-muted-foreground'>
                      {t('report.rowsPaginationExport')}
                    </p>
                  </div>
                </div>
                <div className='flex items-start gap-3'>
                  <span className='flex size-8 shrink-0 items-center justify-center rounded-md bg-accent text-accent-foreground'>
                    <FilePenLine className='size-4' aria-hidden />
                  </span>
                  <div>
                    <p className='text-sm font-medium'>
                      {t('report.designer')}
                    </p>
                    <p className='mt-0.5 text-xs leading-5 text-muted-foreground'>
                      {t('report.originFieldsSharing')}
                    </p>
                  </div>
                </div>
              </div>
            </section>
            <div className='rounded-lg border border-primary/25 bg-accent/35 p-4'>
              <div className='flex items-start gap-3'>
                <Share2
                  className='mt-0.5 size-4 shrink-0 text-primary'
                  aria-hidden
                />
                <p className='text-sm leading-6 text-muted-foreground'>
                  {t('report.sharedReadOnly')}
                </p>
              </div>
            </div>
          </aside>
        </div>
      </Main>
    </>
  )
}

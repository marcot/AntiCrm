import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  Check,
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
  RefreshCw,
  X,
} from 'lucide-react'
import { toast } from 'sonner'
import { api } from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { rottaRecord } from '@/lib/record-routes'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { ActionTooltip } from '@/components/action-tooltip'
import { GRIGLIA } from '@/components/griglia'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { TestoConLink } from '@/components/testo-con-link'
import { nomeTipo, useTipi, valoreLeggibile, type Proposta } from './api'
import { NotaProposta } from './nota-proposta'
import { ValoreProposto } from './valore-proposto'

const TUTTI = '__tutti__'
const DIMENSIONE_PAGINA = 50
const DIMENSIONE_BLOCCO_APPLICAZIONE = 10

export function PropostePage({
  jobId,
  propostaId,
}: {
  jobId?: number
  propostaId?: number
}) {
  const qc = useQueryClient()
  const { t } = useI18n()
  const { data: tipi = [] } = useTipi()
  const [tipo, setTipo] = useState(TUTTI)
  const [confMin, setConfMin] = useState('0')
  const [pagina, setPagina] = useState(1)
  const [sel, setSel] = useState<Set<number>>(new Set())
  const [applicazione, setApplicazione] = useState<{
    processate: number
    totale: number
  } | null>(null)
  useEffect(() => {
    setPagina(1)
    setSel(new Set())
  }, [tipo, confMin, jobId, propostaId])
  const { data, isFetching, refetch } = useQuery({
    queryKey: ['proposte', 'lista', tipo, confMin, jobId, propostaId, pagina],
    queryFn: async () =>
      (
        await api.get<{ total: number; rows: Proposta[] }>('/proposte', {
          params: {
            tipo: tipo === TUTTI ? undefined : tipo,
            confMin: confMin === '0' ? undefined : confMin,
            jobId,
            propostaId,
            page: pagina,
          },
        })
      ).data,
  })
  const decidi = useMutation({
    mutationFn: async ({
      ids,
      azione,
    }: {
      ids: number[]
      azione: 'applica' | 'rifiuta'
    }) => {
      const invia = async (blocco: number[]) =>
        (
          await api.post<{ ok: number; errori: string[] }>('/proposte/decidi', {
            ids: blocco,
            azione,
          })
        ).data
      if (azione === 'rifiuta') return invia(ids)

      const risultato = { ok: 0, errori: [] as string[] }
      setApplicazione({ processate: 0, totale: ids.length })
      for (
        let indice = 0;
        indice < ids.length;
        indice += DIMENSIONE_BLOCCO_APPLICAZIONE
      ) {
        const blocco = ids.slice(
          indice,
          indice + DIMENSIONE_BLOCCO_APPLICAZIONE
        )
        const r = await invia(blocco)
        risultato.ok += r.ok
        risultato.errori.push(...r.errori)
        setApplicazione({
          processate: indice + blocco.length,
          totale: ids.length,
        })
      }
      return risultato
    },
    onSuccess: (r, v) => {
      toast.success(
        v.azione === 'applica'
          ? t('suggestions.applied', { count: formatNumero(r.ok) })
          : t('suggestions.rejected', { count: formatNumero(r.ok) })
      )
      if (r.errori.length)
        toast.error(
          t('suggestions.notApplied', {
            count: r.errori.length,
            errors: r.errori.slice(0, 3).join('; '),
          })
        )
      setSel(new Set())
      qc.invalidateQueries({ queryKey: ['proposte'] })
      qc.invalidateQueries({ queryKey: ['cruscotto'] })
    },
    onError: (_, v) =>
      toast.error(
        v.azione === 'applica'
          ? t('suggestions.applyFailed')
          : t('suggestions.rejectFailed')
      ),
    onSettled: () => setApplicazione(null),
  })
  const rows = data?.rows ?? []
  const totale = data?.total ?? 0
  const pagine = Math.max(1, Math.ceil(totale / DIMENSIONE_PAGINA))
  const paginaCorrente = Math.min(pagina, pagine)
  useEffect(() => {
    if (pagina > pagine) setPagina(pagine)
  }, [pagina, pagine])
  const tutti = rows.length > 0 && rows.every((r) => sel.has(r.id))
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle
          title={t('suggestions.title')}
          desc={`${t('suggestions.description')}${jobId ? ` ${t('suggestions.jobOnly', { id: jobId })}` : ''}`}
        >
          <Button
            type='button'
            variant='outline'
            disabled={isFetching || decidi.isPending}
            aria-busy={isFetching}
            onClick={async () => {
              const risultato = await refetch()
              if (risultato.isError) toast.error(t('suggestions.refreshFailed'))
            }}
          >
            <RefreshCw
              className={cn(isFetching && 'motion-safe:animate-spin')}
            />
            {t('suggestions.refresh')}
          </Button>
        </PageTitle>
        {jobId && (
          <Link
            to='/jobs/$id'
            params={{ id: String(jobId) }}
            className='text-sm text-primary hover:underline'
          >
            {t('suggestions.backToJob', { id: jobId })}
          </Link>
        )}
        <div className='flex flex-wrap items-end gap-3'>
          <Label className='pb-2'>
            <Checkbox
              aria-label={t('suggestions.selectAll')}
              checked={tutti}
              disabled={rows.length === 0 || decidi.isPending}
              onCheckedChange={(c) =>
                setSel(c ? new Set(rows.map((r) => r.id)) : new Set())
              }
            />
            {t('suggestions.selectAll')}
          </Label>
          <div className='grid gap-1.5'>
            <Label htmlFor='p-tipo'>{t('suggestions.enrichment')}</Label>
            <Select
              value={tipo}
              onValueChange={setTipo}
              disabled={decidi.isPending}
            >
              <SelectTrigger
                id='p-tipo'
                className='w-64'
                disabled={decidi.isPending}
              >
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value={TUTTI}>{t('suggestions.all')}</SelectItem>
                {tipi.map((t) => (
                  <SelectItem key={t.tipo} value={t.tipo}>
                    {t.nome}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='p-conf'>{t('suggestions.minimumConfidence')}</Label>
            <Select
              value={confMin}
              onValueChange={setConfMin}
              disabled={decidi.isPending}
            >
              <SelectTrigger
                id='p-conf'
                className='w-40'
                disabled={decidi.isPending}
              >
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {['0', '50', '70', '80', '90'].map((c) => (
                  <SelectItem key={c} value={c}>
                    {c === '0' ? t('suggestions.any') : `${c}+`}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <p className='ms-auto text-sm text-muted-foreground'>
            {t('suggestions.pending', {
              count: formatNumero(totale),
            })}
          </p>
        </div>
        {applicazione && (
          <div
            className='grid gap-2 rounded-md border bg-muted/50 px-3 py-3 text-sm'
            role='status'
            aria-live='polite'
          >
            <div className='flex flex-wrap items-center justify-between gap-2'>
              <span className='font-medium'>{t('suggestions.applying')}</span>
              <span className='text-muted-foreground tabular-nums'>
                {t('suggestions.applyingProgress', {
                  done: formatNumero(applicazione.processate),
                  total: formatNumero(applicazione.totale),
                })}
              </span>
            </div>
            <div
              className='h-2 overflow-hidden rounded-full bg-muted'
              role='progressbar'
              aria-valuenow={applicazione.processate}
              aria-valuemin={0}
              aria-valuemax={applicazione.totale}
              aria-label={t('enrichment.progress')}
            >
              <div
                className='h-full bg-primary transition-all'
                style={{
                  width: `${Math.round((applicazione.processate / applicazione.totale) * 100)}%`,
                }}
              />
            </div>
          </div>
        )}
        {sel.size > 0 && (
          <div
            className='flex flex-wrap items-center gap-2 rounded-md border bg-muted/50 px-3 py-2 text-sm'
            role='region'
            aria-label={t('suggestions.actions')}
          >
            <span className='font-medium'>
              {t('suggestions.selected', { count: sel.size })}
            </span>
            <Button
              size='sm'
              className='ms-auto'
              onClick={() =>
                decidi.mutate({ ids: [...sel], azione: 'applica' })
              }
              disabled={decidi.isPending}
            >
              <Check />
              {t('suggestions.apply')}
            </Button>
            <Button
              size='sm'
              variant='outline'
              onClick={() =>
                decidi.mutate({ ids: [...sel], azione: 'rifiuta' })
              }
              disabled={decidi.isPending}
            >
              <X />
              {t('suggestions.reject')}
            </Button>
          </div>
        )}
        <div className={GRIGLIA.contenitore}>
          <Table className={GRIGLIA.tabella}>
            <TableHeader className={GRIGLIA.intestazione}>
              <TableRow>
                <TableHead scope='col' className='w-[22%]'>
                  {t('common.record')}
                </TableHead>
                <TableHead scope='col'>{t('suggestions.proposal')}</TableHead>
                <TableHead scope='col' className='w-24'>
                  {t('suggestions.confidence')}
                </TableHead>
                <TableHead scope='col' className='w-24 text-end'>
                  <span className='sr-only'>{t('suggestions.actions')}</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody className={GRIGLIA.corpo}>
              {rows.map((p) => (
                <TableRow
                  key={p.id}
                  className={cn(GRIGLIA.riga, '@2xl:@max-5xl:grid-cols-3')}
                  data-state={sel.has(p.id) ? 'selected' : undefined}
                >
                  <TableCell className={GRIGLIA.cella}>
                    <div className='flex items-start gap-2'>
                      <Checkbox
                        aria-label={t('suggestions.select', { id: p.id })}
                        checked={sel.has(p.id)}
                        disabled={decidi.isPending}
                        onCheckedChange={(c) => {
                          const n = new Set(sel)
                          if (c) n.add(p.id)
                          else n.delete(p.id)
                          setSel(n)
                        }}
                      />
                      <div className='min-w-0'>
                        <div className='text-sm text-muted-foreground'>
                          {nomeTipo(tipi, p.tipo)}
                        </div>
                        <Link
                          to={rottaRecord(p.entita)}
                          params={{ id: String(p.entitaId) }}
                          className='text-primary hover:underline'
                        >
                          {p.entita === 'Contatto' ? p.contatto : p.azienda}
                        </Link>
                        {p.entita === 'Contatto' && (
                          <div className='text-xs text-muted-foreground'>
                            {p.azienda}
                          </div>
                        )}
                        {(p.aziendaCitta || p.aziendaProvincia) && (
                          <div className='text-xs text-muted-foreground'>
                            {[
                              p.aziendaCitta,
                              p.aziendaProvincia && `(${p.aziendaProvincia})`,
                            ]
                              .filter(Boolean)
                              .join(' ')}
                          </div>
                        )}
                      </div>
                    </div>
                  </TableCell>
                  <TableCell
                    className={cn(
                      GRIGLIA.cella,
                      'text-sm @2xl:@max-5xl:col-span-2'
                    )}
                  >
                    {p.valoreAttuale && p.campo !== 'nuovo-contatto' && (
                      <del className='me-1 text-muted-foreground'>
                        <TestoConLink
                          testo={valoreLeggibile(p.campo, p.valoreAttuale)}
                        />
                      </del>
                    )}
                    <strong>
                      <ValoreProposto
                        campo={p.campo}
                        valore={p.valoreProposto}
                      />
                    </strong>
                    {p.evidenze && <NotaProposta testo={p.evidenze} />}
                  </TableCell>
                  <TableCell className={cn(GRIGLIA.cella, 'tabular-nums')}>
                    <span className='text-xs text-muted-foreground @5xl:hidden'>
                      {t('suggestions.confidence')}:{' '}
                    </span>
                    {p.confidenza}
                  </TableCell>
                  <TableCell
                    className={cn(
                      GRIGLIA.cella,
                      'text-end @2xl:@max-5xl:col-span-2'
                    )}
                  >
                    <div className='flex justify-end gap-1'>
                      <ActionTooltip label={t('suggestions.apply')}>
                        <Button
                          type='button'
                          size='icon'
                          variant='ghost'
                          aria-label={t('suggestions.apply')}
                          onClick={() =>
                            decidi.mutate({ ids: [p.id], azione: 'applica' })
                          }
                          disabled={decidi.isPending}
                        >
                          <Check />
                        </Button>
                      </ActionTooltip>
                      <ActionTooltip label={t('suggestions.reject')}>
                        <Button
                          type='button'
                          size='icon'
                          variant='ghost'
                          aria-label={t('suggestions.reject')}
                          onClick={() =>
                            decidi.mutate({ ids: [p.id], azione: 'rifiuta' })
                          }
                          disabled={decidi.isPending}
                        >
                          <X />
                        </Button>
                      </ActionTooltip>
                    </div>
                  </TableCell>
                </TableRow>
              ))}
              {rows.length === 0 && (
                <TableRow className={GRIGLIA.riga}>
                  <TableCell
                    colSpan={4}
                    className={cn(
                      GRIGLIA.cella,
                      'text-center text-muted-foreground'
                    )}
                  >
                    {t('suggestions.empty')}
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </div>
        <nav
          aria-label={t('list.pagination')}
          className='flex flex-wrap items-center justify-between gap-3 border-t border-border px-1 py-2.5 text-sm'
        >
          <span className='text-muted-foreground'>
            {totale === 0
              ? t('list.results', { count: '0' })
              : t('list.range', {
                  from: formatNumero(
                    (paginaCorrente - 1) * DIMENSIONE_PAGINA + 1
                  ),
                  to: formatNumero(
                    Math.min(paginaCorrente * DIMENSIONE_PAGINA, totale)
                  ),
                  count: formatNumero(totale),
                })}
          </span>
          <div className='flex items-center gap-1'>
            <Button
              variant='outline'
              size='icon'
              className='size-8'
              disabled={isFetching || decidi.isPending || paginaCorrente <= 1}
              onClick={() => setPagina(1)}
              aria-label={t('list.firstPage')}
              title={t('list.firstPage')}
            >
              <ChevronsLeft />
            </Button>
            <Button
              variant='outline'
              size='icon'
              className='size-8'
              disabled={isFetching || decidi.isPending || paginaCorrente <= 1}
              onClick={() => setPagina(paginaCorrente - 1)}
              aria-label={t('list.previousPage')}
              title={t('list.previousPage')}
            >
              <ChevronLeft />
            </Button>
            <Button
              variant='outline'
              size='icon'
              className='size-8'
              disabled={
                isFetching || decidi.isPending || paginaCorrente >= pagine
              }
              onClick={() => setPagina(paginaCorrente + 1)}
              aria-label={t('list.nextPage')}
              title={t('list.nextPage')}
            >
              <ChevronRight />
            </Button>
            <Button
              variant='outline'
              size='icon'
              className='size-8'
              disabled={
                isFetching || decidi.isPending || paginaCorrente >= pagine
              }
              onClick={() => setPagina(pagine)}
              aria-label={t('list.lastPage')}
              title={t('list.lastPage')}
            >
              <ChevronsRight />
            </Button>
          </div>
        </nav>
      </Main>
    </>
  )
}

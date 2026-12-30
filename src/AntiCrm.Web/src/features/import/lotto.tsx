import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ArrowRight, ChevronsLeft, ChevronsRight, Download, ExternalLink, Search } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { percorsoRecord } from '@/lib/record-routes'
import { cn } from '@/lib/utils'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { scaricaBlob } from '@/features/entita/export'
import { type EsitoRiga, type Lotto, type RigaLotto } from './api'

const coloreEsito: Record<EsitoRiga, string> = {
  Nuovo: 'text-green-700 dark:text-green-400',
  Aggiornato: 'text-blue-700 dark:text-blue-400',
  Invariato: 'text-muted-foreground',
  Saltato: 'text-muted-foreground',
  Conflitto: 'text-amber-700 dark:text-amber-400',
  Errore: 'text-red-700 dark:text-red-400',
}

type Filtro = EsitoRiga | 'avvisi' | null

const esitoSingolare: Record<EsitoRiga, string> = {
  Nuovo: 'Nuova',
  Aggiornato: 'Aggiornata',
  Invariato: 'Invariata',
  Saltato: 'Saltata',
  Conflitto: 'Conflitto',
  Errore: 'Errore',
}

function useDebounced(value: string, ms: number) {
  const [debounced, setDebounced] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), ms)
    return () => clearTimeout(timer)
  }, [value, ms])
  return debounced
}

/** Riepilogo e righe di un lotto (dry-run o applicato). */
export function LottoDettaglio({ lotto }: { lotto: Lotto }) {
  const [filtro, setFiltro] = useState<Filtro>(null)
  const [testo, setTesto] = useState('')
  const ricerca = useDebounced(testo.trim(), 250)
  const [page, setPage] = useState(1)
  const { data } = useQuery({
    queryKey: ['import', 'righe', lotto.id, lotto.stato, filtro, ricerca, page],
    queryFn: async () =>
      (
        await api.get<{ total: number; rows: RigaLotto[] }>(`/import/${lotto.id}/righe`, {
          params: { esito: filtro && filtro !== 'avvisi' ? filtro : undefined, avvisi: filtro === 'avvisi' || undefined, q: ricerca || undefined, page },
        })
      ).data,
  })
  const conteggi: { k: Filtro; label: string; n: number }[] = [
    { k: null, label: 'Righe', n: lotto.righe },
    { k: 'Nuovo', label: 'Nuove', n: lotto.nuovi },
    { k: 'Aggiornato', label: 'Aggiornate', n: lotto.aggiornati },
    { k: 'Invariato', label: 'Invariate', n: lotto.invariati },
    { k: 'Saltato', label: 'Saltate', n: lotto.saltati },
    { k: 'Errore', label: 'Errori e conflitti', n: lotto.errori },
    { k: 'avvisi', label: 'Con avvisi', n: lotto.avvisi },
  ]
  const pagine = Math.max(1, Math.ceil((data?.total ?? 0) / 100))
  const report = async () => {
    const r = await api.get(`/import/${lotto.id}/report.csv`, { responseType: 'blob' })
    scaricaBlob(r.data as Blob, `report-import-${lotto.id}.csv`)
  }
  const confrontoPiva = async () => {
    try {
      const r = await api.get(`/import/${lotto.id}/confronto.xlsx`, { responseType: 'blob' })
      scaricaBlob(r.data as Blob, `confronto-import-${lotto.id}.xlsx`)
    } catch (e) {
      toast.error(errorMessage(e))
    }
  }

  return (
    <div className='grid gap-4'>
      <div className='grid grid-cols-2 gap-2 sm:grid-cols-4 lg:grid-cols-7' role='group' aria-label='Filtra le righe per esito'>
        {conteggi.map((c) => (
          <button
            key={c.label}
            type='button'
            aria-pressed={filtro === c.k}
            onClick={() => {
              setFiltro(c.k)
              setPage(1)
            }}
            className={cn('rounded-md border p-3 text-start transition-colors hover:bg-muted', filtro === c.k && 'border-primary bg-muted')}
          >
            <div className='text-2xl font-semibold tabular-nums'>{formatNumero(c.n)}</div>
            <div className={cn('text-sm', filtro === c.k ? 'text-foreground' : 'text-muted-foreground')}>{c.label}</div>
          </button>
        ))}
      </div>
      <div className='flex flex-wrap items-center justify-between gap-2'>
        <div className='relative w-full max-w-sm'>
          <Search className='pointer-events-none absolute start-2.5 top-1/2 size-4 -translate-y-1/2 text-muted-foreground' aria-hidden />
          <Input
            type='search'
            value={testo}
            onChange={(e) => {
              setTesto(e.target.value)
              setPage(1)
            }}
            placeholder='Cerca per chiave, messaggio, campo o numero riga…'
            aria-label='Cerca nelle righe del lotto'
            className='ps-8'
          />
        </div>
        <div className='flex items-center gap-3'>
          {ricerca && <span className='text-sm text-muted-foreground'>{formatNumero(data?.total ?? 0)} risultati</span>}
          <Button variant='outline' size='sm' onClick={report}>
            <Download />
            Scarica report CSV
          </Button>
          <Button variant='outline' size='sm' onClick={confrontoPiva}>
            <Download />
            Scarica confronto P.IVA (Excel)
          </Button>
        </div>
      </div>
      <div className='overflow-x-auto rounded-md border'>
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead scope='col'>Riga</TableHead>
              <TableHead scope='col'>Chiave</TableHead>
              <TableHead scope='col'>Esito</TableHead>
              <TableHead scope='col'>Dettaglio</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {data?.rows.map((r) => (
              <TableRow key={r.numeroRiga}>
                <TableCell className='tabular-nums'>{r.numeroRiga}</TableCell>
                <TableCell className='font-mono text-sm'>
                  {r.aziendaId ? (
                    <Link to='/companies/$id' params={{ id: String(r.aziendaId) }} className='text-primary hover:underline'>
                      {r.chiave ?? '—'}
                    </Link>
                  ) : (
                    (r.chiave ?? '—')
                  )}
                </TableCell>
                <TableCell className={cn('font-medium', coloreEsito[r.esito])}>{esitoSingolare[r.esito]}</TableCell>
                <TableCell className='max-w-3xl text-sm'>
                  {r.messaggio && <p className={r.esito === 'Errore' || r.esito === 'Conflitto' ? 'text-destructive' : 'text-amber-700 dark:text-amber-400'}>{r.messaggio}</p>}
                  {r.conflittoId && r.conflittoEntita && (
                    <p>
                      <a
                        href={percorsoRecord(r.conflittoEntita, r.conflittoId)}
                        target='_blank'
                        rel='noreferrer noopener'
                        title='Apri il record esistente in una nuova finestra'
                        className='inline-flex items-center gap-1 text-primary hover:underline'
                      >
                        <ExternalLink className='size-3' aria-hidden />
                        Verifica {r.conflittoEtichetta ?? 'il record esistente'}
                      </a>
                    </p>
                  )}
                  {r.differenze && (
                    <ul className='grid gap-0.5'>
                      {r.differenze.slice(0, 8).map((d, i) => (
                        <li key={i} className='flex flex-wrap items-center gap-1'>
                          <Badge variant='outline'>{d.campo}</Badge>
                          {d.vecchio !== null && (
                            <>
                              <del className='text-muted-foreground'>{d.vecchio.slice(0, 80)}</del>
                              <ArrowRight className='size-3' aria-label='diventa' />
                            </>
                          )}
                          <span>{(d.nuovo ?? '—').slice(0, 80)}</span>
                        </li>
                      ))}
                      {r.differenze.length > 8 && <li className='text-muted-foreground'>… e altri {r.differenze.length - 8} campi</li>}
                    </ul>
                  )}
                </TableCell>
              </TableRow>
            ))}
            {data && data.rows.length === 0 && (
              <TableRow>
                <TableCell colSpan={4} className='text-center text-muted-foreground'>
                  Nessuna riga.
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </div>
      {pagine > 1 && (
        <div className='flex items-center justify-end gap-2 text-sm'>
          <Button variant='outline' size='icon' className='size-8' disabled={page <= 1} onClick={() => setPage(1)} aria-label='Prima pagina' title='Prima pagina'>
            <ChevronsLeft />
          </Button>
          <Button variant='outline' size='sm' disabled={page <= 1} onClick={() => setPage(page - 1)}>
            Precedenti
          </Button>
          <span>
            {page} / {pagine}
          </span>
          <Button variant='outline' size='sm' disabled={page >= pagine} onClick={() => setPage(page + 1)}>
            Successive
          </Button>
          <Button variant='outline' size='icon' className='size-8' disabled={page >= pagine} onClick={() => setPage(pagine)} aria-label='Ultima pagina' title='Ultima pagina'>
            <ChevronsRight />
          </Button>
        </div>
      )}
    </div>
  )
}

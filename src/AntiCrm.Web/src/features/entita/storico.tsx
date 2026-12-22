import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { AlertTriangle, ArrowRight, CheckCircle2, ChevronsLeft, ChevronsRight, XCircle } from 'lucide-react'
import { api, type StoricoRiga } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { cn } from '@/lib/utils'
import { useUtenti } from '@/stores/auth-store'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { CampoScheda } from '@/features/entita/scheda'

const TUTTI = '__tutti__'
const operazioni = { Insert: 'Inserito', Update: 'Modificato', Delete: 'Eliminato', Evento: 'Evento' } as const

function Valore({ v }: { v: string | null }) {
  if (v === null || v === '') return <span className='text-muted-foreground'>—</span>
  return <span className='break-words whitespace-pre-wrap'>{v.length > 300 ? `${v.slice(0, 300)}…` : v}</span>
}

/** Storico modifiche per campo: campo, vecchio → nuovo, utente, data, origine. */
export function Storico({ url }: { url: string }) {
  const { nome, lista } = useUtenti()
  const [campo, setCampo] = useState<string>(TUTTI)
  const [utente, setUtente] = useState<string>(TUTTI)
  const [page, setPage] = useState(1)
  const { data, isLoading, error } = useQuery({
    queryKey: ['storico', url, campo, utente, page],
    queryFn: async () =>
      (
        await api.get<{ total: number; campi: string[]; rows: StoricoRiga[] }>(url, {
          params: { campo: campo === TUTTI ? undefined : campo, utente: utente === TUTTI ? undefined : utente, page },
        })
      ).data,
  })
  const pagine = Math.max(1, Math.ceil((data?.total ?? 0) / 100))
  return (
    <div className='grid gap-3'>
      <div className='flex flex-wrap gap-3'>
        <div className='grid gap-1.5'>
          <Label htmlFor='storico-campo'>Campo</Label>
          <Select value={campo} onValueChange={(v) => { setCampo(v); setPage(1) }}>
            <SelectTrigger id='storico-campo' className='w-56'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value={TUTTI}>Tutti i campi</SelectItem>
              {(data?.campi ?? []).map((c) => (
                <SelectItem key={c} value={c}>
                  {c}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <div className='grid gap-1.5'>
          <Label htmlFor='storico-utente'>Utente</Label>
          <Select value={utente} onValueChange={(v) => { setUtente(v); setPage(1) }}>
            <SelectTrigger id='storico-utente' className='w-56'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value={TUTTI}>Tutti gli utenti</SelectItem>
              <SelectItem value='system'>Sistema</SelectItem>
              {lista.map((u) => (
                <SelectItem key={u.id} value={u.id}>
                  {u.nome}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      </div>
      {error && <p role='alert' className='text-sm text-destructive'>Storico non disponibile. Riprova più tardi.</p>}
      <Table
        containerClassName='rounded-md border'
        containerProps={{ role: 'region', 'aria-label': 'Tabella dello storico', tabIndex: 0 }}
      >
          <TableHeader>
            <TableRow>
              <TableHead scope='col'>Data</TableHead>
              <TableHead scope='col'>Utente</TableHead>
              <TableHead scope='col'>Record</TableHead>
              <TableHead scope='col'>Campo</TableHead>
              <TableHead scope='col'>Modifica</TableHead>
              <TableHead scope='col'>Origine</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading && (
              <TableRow>
                <TableCell colSpan={6}>Caricamento…</TableCell>
              </TableRow>
            )}
            {data?.rows.map((r) => (
              <TableRow
                key={r.id}
                className={cn(
                  r.livello === 'avviso' && 'bg-amber-50 dark:bg-amber-950/30',
                  r.livello === 'errore' && 'bg-red-50 dark:bg-red-950/30'
                )}
              >
                <TableCell className='whitespace-nowrap tabular-nums'>{formatDataOra(r.data)}</TableCell>
                <TableCell className='whitespace-nowrap'>{nome(r.utenteId)}</TableCell>
                <TableCell className='whitespace-nowrap'>
                  {r.entita === 'Contatto' ? (
                    <Link to='/contacts/$id' params={{ id: String(r.entitaId) }} className='text-primary hover:underline'>
                      {r.etichetta}
                    </Link>
                  ) : r.entita === 'Azienda' ? (
                    'Azienda'
                  ) : r.entita === 'ChiaveEsterna' ? (
                    'Chiave esterna'
                  ) : r.entita === 'RecordOggetto' ? (
                    r.etichetta ?? 'Record custom'
                  ) : (
                    r.entita
                  )}
                  <div className='text-xs text-muted-foreground'>{operazioni[r.operazione]}</div>
                </TableCell>
                <TableCell className='font-medium'>{r.campo}</TableCell>
                <TableCell className='max-w-xl'>
                  {r.operazione === 'Evento' ? (
                    <span className='flex items-start gap-2'>
                      {r.livello === 'errore' ? (
                        <XCircle className='mt-0.5 size-4 shrink-0 text-destructive' aria-label='Errore' />
                      ) : r.livello === 'avviso' ? (
                        <AlertTriangle className='mt-0.5 size-4 shrink-0 text-amber-600' aria-label='Avviso' />
                      ) : (
                        <CheckCircle2 className='mt-0.5 size-4 shrink-0 text-green-700 dark:text-green-500' aria-label='Esito' />
                      )}
                      <Valore v={r.valoreNuovo} />
                    </span>
                  ) : r.operazione === 'Update' ? (
                    <div className='flex flex-wrap items-start gap-2'>
                      <del className='text-muted-foreground'>
                        <Valore v={r.valoreVecchio} />
                      </del>
                      <ArrowRight className='mt-0.5 size-4 shrink-0' aria-label='diventa' />
                      <ins className='no-underline'>
                        <Valore v={r.valoreNuovo} />
                      </ins>
                    </div>
                  ) : (
                    <Valore v={r.operazione === 'Delete' ? r.valoreVecchio : r.valoreNuovo} />
                  )}
                </TableCell>
                <TableCell>
                  {r.origine === 'Import' && r.origineId ? (
                    <Link to='/setup/import/$id' params={{ id: String(r.origineId) }}>
                      <Badge variant='outline'>Import #{r.origineId}</Badge>
                    </Link>
                  ) : r.origine === 'Arricchimento' && r.origineId ? (
                    <Link to='/jobs/$id' params={{ id: String(r.origineId) }}>
                      <Badge variant='outline'>Job #{r.origineId}</Badge>
                    </Link>
                  ) : (
                    <Badge variant='outline'>{r.origine}</Badge>
                  )}
                </TableCell>
              </TableRow>
            ))}
            {data && data.rows.length === 0 && (
              <TableRow>
                <TableCell colSpan={6} className='text-center text-muted-foreground'>
                  Nessuna modifica.
                </TableCell>
              </TableRow>
            )}
          </TableBody>
      </Table>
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

export function AuditBox({ audit }: { audit: { createdAt: string; createdBy: string | null; updatedAt: string; updatedBy: string | null } }) {
  const { nome } = useUtenti()
  return (
    <>
      <CampoScheda etichetta='Inserito il'>
        {formatDataOra(audit.createdAt)} da {nome(audit.createdBy)}
      </CampoScheda>
      <CampoScheda etichetta='Aggiornato il'>
        {formatDataOra(audit.updatedAt)} da {nome(audit.updatedBy)}
      </CampoScheda>
    </>
  )
}

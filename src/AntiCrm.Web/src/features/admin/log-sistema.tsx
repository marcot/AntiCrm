import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import {
  ArrowDown,
  ArrowUp,
  ArrowUpDown,
  ChevronsLeft,
  ChevronsRight,
  RefreshCw,
  Search,
} from 'lucide-react'
import { api } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { cn } from '@/lib/utils'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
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
import { GRIGLIA_COLONNE } from '@/components/griglia'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

type RigaLog = {
  id: number
  data: string
  livello: string
  evento: string
  categoria: string
  messaggio: string
  dettagli: string | null
  utenteId: string | null
  utenteEmail: string | null
  indirizzoIp: string | null
  provenienzaIp: string | null
  metodo: string | null
  percorso: string | null
  traceId: string | null
}

type Risultato = {
  totale: number
  pagina: number
  perPagina: number
  righe: RigaLog[]
}
type Ordine = 'data' | 'livello' | 'evento' | 'utente' | 'ip'
type Filtri = { testo: string; da: string; a: string; livello: string }

const VUOTI: Filtri = { testo: '', da: '', a: '', livello: 'tutti' }

function isoLocale(valore: string, fineIntervallo = false) {
  if (!valore) return undefined
  const data = new Date(valore)
  if (Number.isNaN(data.getTime())) return undefined
  if (fineIntervallo) data.setSeconds(59, 999)
  return data.toISOString()
}

function IntestazioneOrdinabile({
  campo,
  attuale,
  desc,
  children,
  onChange,
}: {
  campo: Ordine
  attuale: Ordine
  desc: boolean
  children: React.ReactNode
  onChange: (campo: Ordine) => void
}) {
  const Icona = attuale !== campo ? ArrowUpDown : desc ? ArrowDown : ArrowUp
  return (
    <button
      type='button'
      onClick={() => onChange(campo)}
      className='inline-flex items-center gap-1 rounded-sm font-medium hover:text-primary focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none'
      aria-label={`Ordina per ${String(children)}`}
    >
      {children}
      <Icona
        className={cn('size-3.5', attuale !== campo && 'text-muted-foreground')}
        aria-hidden
      />
    </button>
  )
}

function Livello({ valore }: { valore: string }) {
  if (valore === 'Avviso')
    return (
      <Badge
        variant='outline'
        className='border-amber-500/50 bg-amber-500/10 text-amber-700 dark:text-amber-400'
      >
        {valore}
      </Badge>
    )
  const variant =
    valore === 'Errore' || valore === 'Critico'
      ? 'destructive'
      : valore === 'Sicurezza'
        ? 'secondary'
        : 'outline'
  return <Badge variant={variant}>{valore}</Badge>
}

export function LogSistemaPage() {
  const [bozza, setBozza] = useState<Filtri>(VUOTI)
  const [filtri, setFiltri] = useState<Filtri>(VUOTI)
  const [ordine, setOrdine] = useState<Ordine>('data')
  const [desc, setDesc] = useState(true)
  const [pagina, setPagina] = useState(1)
  const query = useQuery({
    queryKey: ['log-sistema', filtri, ordine, desc, pagina],
    queryFn: async () =>
      (
        await api.get<Risultato>('/admin/log-sistema', {
          params: {
            q: filtri.testo || undefined,
            da: isoLocale(filtri.da),
            a: isoLocale(filtri.a, true),
            livello: filtri.livello === 'tutti' ? undefined : filtri.livello,
            ordine,
            desc,
            page: pagina,
          },
        })
      ).data,
  })
  const dati = query.data
  const pagine = Math.max(
    1,
    Math.ceil((dati?.totale ?? 0) / (dati?.perPagina ?? 50))
  )
  const cambiaOrdine = (campo: Ordine) => {
    if (ordine === campo) setDesc((v) => !v)
    else {
      setOrdine(campo)
      setDesc(campo === 'data')
    }
    setPagina(1)
  }
  const applica = () => {
    setFiltri(bozza)
    setPagina(1)
  }

  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle
          title='Log di sistema'
          desc='Errori applicativi ed eventi di sicurezza. Accessi e modifiche della password includono la provenienza IP.'
        >
          <Button
            variant='outline'
            onClick={() => query.refetch()}
            disabled={query.isFetching}
          >
            <RefreshCw className={cn(query.isFetching && 'animate-spin')} />
            Aggiorna
          </Button>
        </PageTitle>

        <form
          className='grid gap-3 rounded-md border p-3 md:grid-cols-2 xl:grid-cols-[minmax(16rem,1fr)_13rem_13rem_11rem_auto] xl:items-end'
          onSubmit={(e) => {
            e.preventDefault()
            applica()
          }}
        >
          <div className='grid gap-1.5'>
            <Label htmlFor='log-testo'>Cerca nel log</Label>
            <Input
              id='log-testo'
              type='search'
              value={bozza.testo}
              onChange={(e) =>
                setBozza((f) => ({ ...f, testo: e.target.value }))
              }
              placeholder='Messaggio, evento, utente, IP…'
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='log-da'>Da</Label>
            <Input
              id='log-da'
              type='datetime-local'
              value={bozza.da}
              onChange={(e) => setBozza((f) => ({ ...f, da: e.target.value }))}
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='log-a'>A</Label>
            <Input
              id='log-a'
              type='datetime-local'
              value={bozza.a}
              onChange={(e) => setBozza((f) => ({ ...f, a: e.target.value }))}
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='log-livello'>Livello</Label>
            <Select
              value={bozza.livello}
              onValueChange={(livello) => setBozza((f) => ({ ...f, livello }))}
            >
              <SelectTrigger id='log-livello' className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='tutti'>Tutti</SelectItem>
                <SelectItem value='Critico'>Critico</SelectItem>
                <SelectItem value='Errore'>Errore</SelectItem>
                <SelectItem value='Avviso'>Avviso</SelectItem>
                <SelectItem value='Sicurezza'>Sicurezza</SelectItem>
                <SelectItem value='Informazione'>Informazione</SelectItem>
              </SelectContent>
            </Select>
          </div>
          <div className='flex gap-2 md:col-span-2 xl:col-span-1'>
            <Button type='submit'>
              <Search />
              Cerca
            </Button>
            <Button
              type='button'
              variant='ghost'
              onClick={() => {
                setBozza(VUOTI)
                setFiltri(VUOTI)
                setPagina(1)
              }}
            >
              Azzera
            </Button>
          </div>
        </form>

        <div className={GRIGLIA_COLONNE.contenitore}>
          <Table className={GRIGLIA_COLONNE.tabella}>
            <TableHeader className={GRIGLIA_COLONNE.intestazione}>
              <TableRow>
                <TableHead scope='col' className='w-28'>
                  <IntestazioneOrdinabile
                    campo='data'
                    attuale={ordine}
                    desc={desc}
                    onChange={cambiaOrdine}
                  >
                    Data e ora
                  </IntestazioneOrdinabile>
                </TableHead>
                <TableHead scope='col' className='w-24'>
                  <IntestazioneOrdinabile
                    campo='livello'
                    attuale={ordine}
                    desc={desc}
                    onChange={cambiaOrdine}
                  >
                    Livello
                  </IntestazioneOrdinabile>
                </TableHead>
                <TableHead scope='col' className='w-[15%]'>
                  <IntestazioneOrdinabile
                    campo='evento'
                    attuale={ordine}
                    desc={desc}
                    onChange={cambiaOrdine}
                  >
                    Evento
                  </IntestazioneOrdinabile>
                </TableHead>
                <TableHead scope='col'>
                  Messaggio
                </TableHead>
                <TableHead scope='col' className='w-[15%]'>
                  <IntestazioneOrdinabile
                    campo='utente'
                    attuale={ordine}
                    desc={desc}
                    onChange={cambiaOrdine}
                  >
                    Utente
                  </IntestazioneOrdinabile>
                </TableHead>
                <TableHead scope='col' className='w-40'>
                  <IntestazioneOrdinabile
                    campo='ip'
                    attuale={ordine}
                    desc={desc}
                    onChange={cambiaOrdine}
                  >
                    Indirizzo IP
                  </IntestazioneOrdinabile>
                </TableHead>
                <TableHead scope='col' className='w-[16%]'>
                  Richiesta
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody className={GRIGLIA_COLONNE.corpo}>
              {(dati?.righe ?? []).map((riga) => (
                <TableRow key={riga.id} className={GRIGLIA_COLONNE.riga}>
                  <TableCell className={cn(GRIGLIA_COLONNE.cella, 'text-xs tabular-nums')}>
                    {formatDataOra(riga.data)}
                  </TableCell>
                  <TableCell className={GRIGLIA_COLONNE.cella}>
                    <Livello valore={riga.livello} />
                  </TableCell>
                  <TableCell className={cn(GRIGLIA_COLONNE.cella, GRIGLIA_COLONNE.intera)}>
                    <div className='font-medium'>{riga.evento}</div>
                    <div className='text-xs text-muted-foreground'>
                      {riga.categoria}
                    </div>
                  </TableCell>
                  <TableCell className={cn(GRIGLIA_COLONNE.cella, GRIGLIA_COLONNE.intera)}>
                    <p>{riga.messaggio}</p>
                    {riga.dettagli && (
                      <details className='mt-2 text-xs'>
                        <summary className='cursor-pointer text-muted-foreground hover:text-foreground'>
                          Dettagli tecnici
                        </summary>
                        <pre className='mt-2 max-h-72 overflow-auto rounded bg-muted p-2 [overflow-wrap:anywhere] whitespace-pre-wrap'>
                          {riga.dettagli}
                        </pre>
                      </details>
                    )}
                  </TableCell>
                  <TableCell className={GRIGLIA_COLONNE.cella}>
                    <span className={GRIGLIA_COLONNE.etichetta}>Utente</span>
                    <div>{riga.utenteEmail || '—'}</div>
                    {riga.utenteId && (
                      <div className='text-xs text-muted-foreground'>
                        {riga.utenteId}
                      </div>
                    )}
                  </TableCell>
                  <TableCell className={GRIGLIA_COLONNE.cella}>
                    <span className={GRIGLIA_COLONNE.etichetta}>Indirizzo IP</span>
                    <div className='tabular-nums'>{riga.indirizzoIp || '—'}</div>
                    {riga.provenienzaIp && (
                      <div className='mt-1 text-xs text-muted-foreground'>
                        {riga.provenienzaIp}
                      </div>
                    )}
                  </TableCell>
                  <TableCell className={cn(GRIGLIA_COLONNE.cella, GRIGLIA_COLONNE.intera)}>
                    <span className={GRIGLIA_COLONNE.etichetta}>Richiesta</span>
                    {riga.percorso ? (
                      <div>
                        {[riga.metodo, riga.percorso].filter(Boolean).join(' ')}
                      </div>
                    ) : (
                      '—'
                    )}
                    {riga.traceId && (
                      <div className='mt-1 text-xs text-muted-foreground'>
                        Trace {riga.traceId}
                      </div>
                    )}
                  </TableCell>
                </TableRow>
              ))}
              {!query.isLoading && (dati?.righe.length ?? 0) === 0 && (
                <TableRow className={GRIGLIA_COLONNE.riga}>
                  <TableCell
                    colSpan={7}
                    className='py-10 text-center text-muted-foreground @max-6xl:col-span-2 @max-6xl:block'
                  >
                    Nessun log corrisponde ai filtri.
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </div>

        <div className='flex flex-wrap items-center justify-end gap-2 text-sm'>
          <span className='me-auto text-muted-foreground'>
            {formatNumero(dati?.totale ?? 0)} eventi
          </span>
          <Button
            variant='outline'
            size='icon'
            className='size-8'
            disabled={pagina <= 1}
            onClick={() => setPagina(1)}
            aria-label='Prima pagina'
            title='Prima pagina'
          >
            <ChevronsLeft />
          </Button>
          <Button
            variant='outline'
            size='sm'
            disabled={pagina <= 1}
            onClick={() => setPagina((p) => p - 1)}
          >
            Precedenti
          </Button>
          <span className='tabular-nums'>
            {pagina} / {pagine}
          </span>
          <Button
            variant='outline'
            size='sm'
            disabled={pagina >= pagine}
            onClick={() => setPagina((p) => p + 1)}
          >
            Successive
          </Button>
          <Button
            variant='outline'
            size='icon'
            className='size-8'
            disabled={pagina >= pagine}
            onClick={() => setPagina(pagine)}
            aria-label='Ultima pagina'
            title='Ultima pagina'
          >
            <ChevronsRight />
          </Button>
        </div>
      </Main>
    </>
  )
}

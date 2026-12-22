import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ArrowRight, Building2, Mail, RefreshCw, Send, UserRound } from 'lucide-react'
import { Badge } from '@/components/ui/badge'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { api } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'

type FeedRow = {
  id: number
  tipo: string
  entita: 'Azienda' | 'Contatto'
  entitaId: number
  stato: string
  confidenza: number
  valoreVecchio: string | null
  valoreNuovo: string | null
  evidenze: string | null
  jobId: number | null
  attivitaId: number | null
  rilevatoIl: string
  azienda: { id: number; ragioneSociale: string; paese: string | null; settore: string | null } | null
  contatto: string | null
  job: { id: number; tipo: string; descrizione: string | null; stato: string } | null
}

type FeedResponse = { total: number; rows: FeedRow[] }
type StatsResponse = { righe: { paese: string | null; settore: string | null; qualifica: string | null; ingressi: number; uscite: number; cambiRuolo: number; tassoTurnover: number }[] }

const titoli: Record<string, string> = {
  'entrato-in-azienda': 'Nuovo ingresso in azienda',
  'uscito-da-azienda': 'Uscita dall’azienda',
  'cambio-azienda': 'Cambio di azienda',
  'cambio-ruolo': 'Cambio di ruolo',
  'nuovo-contatto': 'Nuovo contatto',
  'aggiornamento-azienda': 'Aggiornamento azienda',
  'bozza-email': 'Bozza email creata',
  'email-inviata': 'Email inviata',
}

// Eventi delle email: certi per costruzione, quindi senza confidenza; l'oggetto dell'email è il valore nuovo.
const tipiEmail = new Set(['bozza-email', 'email-inviata'])

function Icona({ row }: { row: FeedRow }) {
  if (row.tipo === 'email-inviata') return <Send className='size-4' />
  if (row.tipo === 'bozza-email') return <Mail className='size-4' />
  return row.entita === 'Contatto' ? <UserRound className='size-4' /> : <Building2 className='size-4' />
}

function useFeed() {
  return useQuery({
    queryKey: ['feed'],
    queryFn: async () => (await api.get<FeedResponse>('/feed?pageSize=50')).data,
    refetchInterval: 30_000,
  })
}

function useStats() {
  return useQuery({
    queryKey: ['feed', 'statistiche'],
    queryFn: async () => (await api.get<StatsResponse>('/feed/statistiche?raggruppa=settore')).data,
  })
}

export function FeedPage() {
  const feed = useFeed()
  const stats = useStats()
  return (
    <>
      <PageHeader />
      <Main className='grid gap-6 [&>*]:min-w-0'>
        <PageTitle title='Feed' desc='Aggiornamenti rilevati sulle aziende e sui contatti osservati.'>
          <Badge variant='outline'><RefreshCw className='me-1 size-3' />Aggiornamento automatico</Badge>
        </PageTitle>
        <div className='grid gap-6 lg:grid-cols-[minmax(0,1fr)_20rem]'>
          <Card>
            <CardHeader><CardTitle>Catch up</CardTitle></CardHeader>
            <CardContent className='grid gap-3'>
              {feed.isLoading && <p className='text-sm text-muted-foreground'>Caricamento…</p>}
              {feed.data?.rows.map((row) => <Evento key={row.id} row={row} />)}
              {feed.data && feed.data.rows.length === 0 && <p className='text-sm text-muted-foreground'>Nessun aggiornamento rilevato.</p>}
            </CardContent>
          </Card>
          <Card className='h-fit'>
            <CardHeader><CardTitle>Turnover recente</CardTitle></CardHeader>
            <CardContent className='grid gap-3'>
              {stats.data?.righe.map((r, i) => <div key={`${r.settore ?? 'none'}-${i}`} className='grid gap-1 border-b pb-3 last:border-0'>
                <div className='flex justify-between gap-3 text-sm font-medium'><span>{r.settore ?? 'Non classificato'}</span><span>{r.tassoTurnover}%</span></div>
                <p className='text-xs text-muted-foreground'>{formatNumero(r.ingressi)} ingressi · {formatNumero(r.uscite)} uscite · {formatNumero(r.cambiRuolo)} cambi ruolo</p>
              </div>)}
              {stats.data?.righe.length === 0 && <p className='text-sm text-muted-foreground'>Dati insufficienti.</p>}
            </CardContent>
          </Card>
        </div>
      </Main>
    </>
  )
}

function Evento({ row }: { row: FeedRow }) {
  const href = row.entita === 'Contatto' ? `/app/contacts/${row.entitaId}` : `/app/companies/${row.entitaId}`
  const email = tipiEmail.has(row.tipo)
  return <article className='rounded-xl border p-4 transition-colors hover:bg-accent/30'>
    <div className='flex items-start justify-between gap-3'>
      <div className='flex min-w-0 items-start gap-3'>
        <div className='rounded-full bg-primary/10 p-2 text-primary'><Icona row={row} /></div>
        <div className='min-w-0'>
          <h3 className='font-medium'>{titoli[row.tipo] ?? row.tipo}</h3>
          <p className='text-sm text-muted-foreground'>
            {row.entita === 'Contatto' && (
              <Link to='/contacts/$id' params={{ id: String(row.entitaId) }} className='font-medium text-foreground underline-offset-4 hover:underline'>
                {row.contatto ?? `Contatto #${row.entitaId}`}
              </Link>
            )}
            {row.entita === 'Contatto' && row.azienda && ' · '}
            {row.azienda && (
              <Link to='/companies/$id' params={{ id: String(row.azienda.id) }} className='underline-offset-4 hover:underline'>
                {row.azienda.ragioneSociale}
              </Link>
            )}
          </p>
          {email && row.evidenze && <p className='text-xs text-muted-foreground [overflow-wrap:anywhere]'>{row.evidenze}</p>}
        </div>
      </div>
      <span className='shrink-0 text-xs text-muted-foreground'>{formatDataOra(row.rilevatoIl)}</span>
    </div>
    <div className='mt-3 flex flex-wrap items-center gap-2 text-sm'>
      {row.valoreVecchio && <Badge variant='outline'>{row.valoreVecchio}</Badge>}
      {row.valoreVecchio && row.valoreNuovo && <ArrowRight className='size-4 text-muted-foreground' />}
      {row.valoreNuovo && <Badge>{row.valoreNuovo}</Badge>}
      {!email && <>
        <Badge variant={row.stato === 'da-confermare' ? 'secondary' : 'outline'}>{row.stato === 'da-confermare' ? 'Da confermare' : 'Informativo'}</Badge>
        <span className='text-xs text-muted-foreground'>Confidenza {row.confidenza}%</span>
      </>}
    </div>
    <div className='mt-3 flex flex-wrap gap-3 text-sm'>
      <a href={href} className='font-medium text-primary hover:underline'>Apri record</a>
      {row.attivitaId && <Link to='/objects/$name/$id' params={{ name: 'attivita', id: String(row.attivitaId) }} className='text-muted-foreground hover:underline'>Apri attività</Link>}
      {row.jobId && <Link to='/jobs/$id' params={{ id: String(row.jobId) }} className='text-muted-foreground hover:underline'>Job #{row.jobId}</Link>}
    </div>
  </article>
}

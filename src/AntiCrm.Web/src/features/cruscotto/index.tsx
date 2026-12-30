import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { AlertTriangle, ArrowUpRight } from 'lucide-react'
import { api } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { rotteRecord } from '@/lib/record-routes'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { QualificaBadge } from '@/features/entita/qualifica-badge'
import { encodeFilters } from '@/features/entita/query-state'

type RecordRecente = {
  tipo: 'Azienda' | 'Contatto' | 'Oggetto'
  oggettoId: number | null
  nomeOggetto: string
  etichettaOggetto: string
  recordId: number
  titolo: string
  chiaveCrm: string | null
  vistoIl: string
}

type Dati = {
  aziende: number
  contatti: number
  contattiConEmail: number
  emailVerificate: number
  agganciatiLinkedIn: number
  nonPiuInAzienda: number
  modificheSettimana: number
  proposteInAttesa: number
  jobAttivi: number
  perQualifica: { nome: string; colore: string; n: number }[]
  ultimiImport: {
    id: number
    nomeFile: string
    nuovi: number
    aggiornati: number
    applicatoIl: string
  }[]
  visualizzazioniRecenti: RecordRecente[]
}

function Stat({
  label,
  value,
  to,
  sub,
}: {
  label: string
  value: number
  to?: string
  sub?: string
}) {
  const body = (
    <div className='group flex h-full flex-col gap-3 px-5 py-5 transition-colors hover:bg-accent/40'>
      <div className='flex items-start justify-between gap-2 text-sm font-medium text-muted-foreground'>
        <span>{label}</span>
        {to && (
          <ArrowUpRight
            className='size-4 text-primary opacity-0 transition-opacity group-hover:opacity-100 group-focus-visible:opacity-100'
            aria-hidden
          />
        )}
      </div>
      <div>
        <p className='text-[2rem] leading-none font-semibold tracking-[-0.03em] tabular-nums'>
          {formatNumero(value)}
        </p>
        {/* Anche senza sottotitolo la cella ha la stessa altezza: i quattro numeri stanno sulla stessa riga. */}
        <p className='mt-2 min-h-4 text-xs text-muted-foreground'>{sub}</p>
      </div>
    </div>
  )
  return to ? (
    <Link
      to={to}
      className='focus-visible:z-10 focus-visible:rounded-lg focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none'
    >
      {body}
    </Link>
  ) : (
    body
  )
}

type SessioneLinkedIn = {
  cookie: string | null
  origine: 'proprio' | null
  problema: string | null
  motivo: string | null
}

/** Avviso in home quando l'utente non ha un cookie LinkedIn personale valido (issue 34). */
export function AvvisoLinkedIn() {
  const { t } = useI18n()
  const { data } = useQuery({
    queryKey: ['auth', 'linkedin'],
    queryFn: async () =>
      (await api.get<SessioneLinkedIn>('/auth/linkedin')).data,
    staleTime: 60_000,
  })
  if (!data || (data.origine === 'proprio' && !data.problema)) return null
  const titolo = data.problema
    ? t('linkedin.sessionProblem')
    : t('linkedin.noCookie')
  const testo = data.problema
    ? t('linkedin.problemDescription', { problem: data.problema })
    : t('linkedin.noCookieDescription')
  return (
    <Alert variant='destructive'>
      <AlertTriangle />
      <AlertTitle>{titolo}</AlertTitle>
      <AlertDescription>
        {testo}{' '}
        <Link
          to='/impostazioni-utente'
          className='font-medium underline underline-offset-4'
        >
          {t('linkedin.setupLink')}
        </Link>
      </AlertDescription>
    </Alert>
  )
}

const pct = (a: number, b: number) =>
  b ? `${Math.round((a / b) * 100)}%` : '—'

/** Dati del cruscotto: li condividono tutti i componenti predefiniti (una sola chiamata per pagina). */
function useCruscotto() {
  return useQuery({
    queryKey: ['cruscotto'],
    queryFn: async () => (await api.get<Dati>('/cruscotto')).data,
  })
}

function Qualifiche({ data }: { data: Dati }) {
  const { t } = useI18n()
  const max = Math.max(1, ...data.perQualifica.map((q) => q.n))
  return (
    <ul className='grid gap-1'>
      {data.perQualifica.map((q) => (
        <li key={q.nome}>
          <Link
            to='/companies'
            search={{
              f: encodeFilters([
                { field: 'qualifica', op: 'in', value: [q.nome] },
              ]),
            }}
            className='grid grid-cols-[minmax(7rem,12rem)_minmax(2rem,1fr)_3rem] items-center gap-3 rounded-lg px-2 py-2 transition-colors hover:bg-accent/50 focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none'
          >
            <QualificaBadge nome={q.nome} className='justify-self-start' />
            <span
              className='h-1.5 rounded-full bg-primary/70'
              style={{ width: `${Math.max(1, (q.n / max) * 100)}%` }}
              aria-hidden
            />
            <span className='text-end text-sm font-medium tabular-nums'>
              {formatNumero(q.n)}
            </span>
          </Link>
        </li>
      ))}
      {data.perQualifica.length === 0 && (
        <li className='py-4 text-sm text-muted-foreground'>
          {t('dashboard.qualificationEmpty')}
        </li>
      )}
    </ul>
  )
}

function Attivita({ data }: { data: Dati }) {
  const { t } = useI18n()
  return (
    <div className='grid gap-3 text-sm'>
      <p className='flex justify-between gap-3 border-b border-border/70 pb-3'>
        <span className='text-muted-foreground'>
          {t('dashboard.changesLast7Days')}
        </span>
        <strong className='font-semibold tabular-nums'>
          {formatNumero(data.modificheSettimana)}
        </strong>
      </p>
      <p className='flex justify-between gap-3'>
        <span className='text-muted-foreground'>
          {t('dashboard.linkedinContacts')}
        </span>
        <strong className='font-semibold tabular-nums'>
          {formatNumero(data.agganciatiLinkedIn)}
        </strong>
      </p>
      {data.nonPiuInAzienda > 0 && (
        <Link
          to='/contacts'
          search={{
            f: encodeFilters([
              { field: 'statoImpiego', op: 'in', value: ['Cambiato'] },
            ]),
          }}
          className='text-primary underline-offset-4 hover:underline'
        >
          {t('dashboard.contactsNoLonger', {
            count: formatNumero(data.nonPiuInAzienda),
          })}
        </Link>
      )}
    </div>
  )
}

function RecordRecenti({ data }: { data: Dati }) {
  const { t } = useI18n()
  const link = (record: RecordRecente, contenuto: React.ReactNode) => {
    if (record.tipo === 'Azienda')
      return (
        <Link
          to={rotteRecord.Azienda}
          params={{ id: String(record.recordId) }}
          className='block rounded-md px-2 py-1.5 transition-colors hover:bg-accent/50 focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none'
        >
          {contenuto}
        </Link>
      )
    if (record.tipo === 'Contatto')
      return (
        <Link
          to={rotteRecord.Contatto}
          params={{ id: String(record.recordId) }}
          className='block rounded-md px-2 py-1.5 transition-colors hover:bg-accent/50 focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none'
        >
          {contenuto}
        </Link>
      )
    return (
      <Link
        to={rotteRecord.Oggetto}
        params={{
          name: record.nomeOggetto,
          id: String(record.recordId),
        }}
        className='block rounded-md px-2 py-1.5 transition-colors hover:bg-accent/50 focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none'
      >
        {contenuto}
      </Link>
    )
  }
  return (
    <ul className='grid gap-0.5 text-sm'>
      {data.visualizzazioniRecenti.map((record) => (
        <li key={`${record.tipo}:${record.oggettoId ?? 0}:${record.recordId}`}>
          {link(
            record,
            <>
              <span className='block truncate font-medium text-primary'>
                {record.titolo}
              </span>
              <span className='flex flex-wrap justify-between gap-x-3 text-xs text-muted-foreground'>
                <span>{record.etichettaOggetto}</span>
                <time dateTime={record.vistoIl}>
                  {formatDataOra(record.vistoIl)}
                </time>
              </span>
            </>
          )}
        </li>
      ))}
      {data.visualizzazioniRecenti.length === 0 && (
        <li className='py-2 text-muted-foreground'>
          {t('dashboard.recentEmpty')}
        </li>
      )}
    </ul>
  )
}

function UltimiImport({ data }: { data: Dati }) {
  const { t } = useI18n()
  return (
    <ul className='divide-y divide-border/70 text-sm'>
      {data.ultimiImport.map((l) => (
        <li key={l.id} className='py-2 first:pt-0 last:pb-0'>
          <Link
            to='/setup/import/$id'
            params={{ id: String(l.id) }}
            className='font-medium text-primary underline-offset-4 hover:underline'
          >
            {l.nomeFile}
          </Link>
          <div className='text-muted-foreground'>
            {t('dashboard.newImports', {
              newCount: formatNumero(l.nuovi),
              updated: formatNumero(l.aggiornati),
              date: formatDataOra(l.applicatoIl),
            })}
          </div>
        </li>
      ))}
      {data.ultimiImport.length === 0 && (
        <li className='text-muted-foreground'>{t('dashboard.noImports')}</li>
      )}
    </ul>
  )
}

/** Componenti predefiniti del Cruscotto: stessi dati e stessa grafica di sempre, ma ora sono componenti di Dashboard. */
export function WidgetCruscotto({ tipo }: { tipo: string }) {
  const { t } = useI18n()
  const { data, isLoading, error, refetch } = useCruscotto()
  if (isLoading) return <Skeleton className='h-32 w-full rounded-xl' />
  if (error || !data)
    return (
      <div role='alert' className='text-sm'>
        <p className='font-medium'>{t('dashboard.widgetError')}</p>
        <Button
          variant='outline'
          size='sm'
          className='mt-2'
          onClick={() => void refetch()}
        >
          {t('common.retry')}
        </Button>
      </div>
    )
  switch (tipo) {
    case 'kpi':
      return (
        <div className='grid grid-cols-2 lg:grid-cols-4 [&>*]:border-border lg:[&>*]:border-r lg:[&>*]:border-b-0 lg:[&>*:last-child]:border-r-0 [&>*:nth-child(-n+2)]:border-b lg:[&>*:nth-child(-n+2)]:border-b-0 [&>*:nth-child(odd)]:border-r'>
          <Stat
            label={t('nav.companies')}
            value={data.aziende}
            to='/companies'
          />
          <Stat
            label={t('nav.contacts')}
            value={data.contatti}
            to='/contacts'
            sub={t('dashboard.withEmail', {
              value: pct(data.contattiConEmail, data.contatti),
            })}
          />
          <Stat
            label={t('dashboard.verifiedEmails')}
            value={data.emailVerificate}
            sub={t('dashboard.emailOf', {
              value: pct(data.emailVerificate, data.contattiConEmail),
            })}
          />
          <Stat
            label={t('nav.suggestions')}
            value={data.proposteInAttesa}
            to='/suggestions'
            sub={t('dashboard.jobsRunning', {
              count: formatNumero(data.jobAttivi),
            })}
          />
        </div>
      )
    case 'qualifiche':
      return <Qualifiche data={data} />
    case 'attivita':
      return <Attivita data={data} />
    case 'import':
      return <UltimiImport data={data} />
    case 'recenti':
      return <RecordRecenti data={data} />
    default:
      return (
        <p className='text-sm text-muted-foreground'>
          {t('dashboard.unknownComponent')}
        </p>
      )
  }
}

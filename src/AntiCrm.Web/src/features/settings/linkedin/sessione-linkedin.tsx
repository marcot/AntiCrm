import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, CheckCircle2, Loader2, PlugZap, XCircle } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { PasswordInput } from '@/components/password-input'
import { Separator } from '@/components/ui/separator'
import { formatDataOra, formatNumero } from '@/lib/format'
import { useI18n } from '@/i18n/provider'

type Esito = { ok: boolean; messaggio: string; millisecondi: number }

type MisuraBudget = { corrente: number; massimo: number }
type ConsumoLinkedIn = {
  giornoUtc: string
  oraUtc: number
  chiamateOggi: number
  chiamateOra: number
  altreOggi: number
  elementiOggi: MisuraBudget
  ricercheOggi: MisuraBudget
  profiliOggi: MisuraBudget
  ricercheOra: MisuraBudget
  profiliOra: MisuraBudget
  avviso: string | null
}
type SessioneLinkedIn = {
  cookie: string | null
  origine: 'proprio' | null
  aggiornatoIl: string | null
  scadeIl: string | null
  problema: string | null
  motivo: string | null
  consumo: ConsumoLinkedIn
}
type DiagnosticaLinkedIn = { configurato: boolean; cookie: string | null; origine: 'proprio' | null; problema: string | null; motivo: string | null }

function RigaConsumo({ etichetta, misura, periodo }: { etichetta: string; misura: MisuraBudget; periodo: string }) {
  const haLimite = misura.massimo > 0
  const raggiunto = haLimite && misura.corrente >= misura.massimo
  const percentuale = haLimite ? Math.min(100, (misura.corrente / misura.massimo) * 100) : 0

  return (
    <div className='grid gap-1.5'>
      <div className='flex flex-wrap items-baseline justify-between gap-x-3 text-sm'>
        <span>{etichetta} <span className='text-xs text-muted-foreground'>({periodo})</span></span>
        <strong className={cn('tabular-nums', raggiunto && 'text-destructive')}>
          {formatNumero(misura.corrente)} / {haLimite ? formatNumero(misura.massimo) : 'senza limite'}
        </strong>
      </div>
      {haLimite && (
        <div
          className='h-1.5 overflow-hidden rounded-full bg-muted'
          role='progressbar'
          aria-label={`${etichetta}, ${periodo}`}
          aria-valuenow={Math.min(misura.corrente, misura.massimo)}
          aria-valuemin={0}
          aria-valuemax={misura.massimo}
        >
          <div className={cn('h-full transition-all', raggiunto ? 'bg-destructive' : 'bg-primary')} style={{ width: `${percentuale}%` }} />
        </div>
      )}
    </div>
  )
}

/**
 * Il cookie li_at è un'impostazione personale: viene usato dagli arricchimenti LinkedIn lanciati dall'utente
 * (ricerca profilo, importazione, verifiche, pagina aziendale, referenti). Ogni utente deve impostare il proprio.
 */
export function SessioneLinkedIn() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data } = useQuery({
    queryKey: ['auth', 'linkedin'],
    queryFn: async () => (await api.get<SessioneLinkedIn>('/auth/linkedin')).data,
    refetchInterval: 30_000,
  })
  const { data: diag } = useQuery({
    queryKey: ['diagnostica'],
    queryFn: async () => (await api.get<{ linkedin: DiagnosticaLinkedIn }>('/diagnostica')).data,
  })
  const linkedin = diag?.linkedin
  const [cookie, setCookie] = useState('')

  const provaLinkedIn = useMutation({
    mutationFn: async () => (await api.post<Esito>('/diagnostica/linkedin')).data,
    onSuccess: (r) => {
      if (r.ok) toast.success(`LinkedIn: ${r.messaggio}`)
      else toast.error(`LinkedIn: ${r.messaggio}`)
      qc.invalidateQueries({ queryKey: ['auth', 'linkedin'] })
      qc.invalidateQueries({ queryKey: ['arricchimenti', 'tipi'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const salva = useMutation({
    mutationFn: async (cancellaCookie: boolean) => api.put('/auth/linkedin', { cookieLinkedIn: cookie || null, cancellaCookie }),
    onSuccess: () => {
      toast.success('Sessione LinkedIn aggiornata')
      setCookie('')
      qc.invalidateQueries({ queryKey: ['auth', 'linkedin'] })
      qc.invalidateQueries({ queryKey: ['arricchimenti', 'tipi'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <div className='grid gap-4'>
      {data?.problema && (
        <Alert variant='destructive'>
          <AlertTriangle />
          <AlertTitle>LinkedIn ha bloccato o rifiutato la tua sessione</AlertTitle>
          <AlertDescription>{data.problema} Aggiorna il cookie qui sotto e riprendi i job in pausa dalla pagina Jobs.</AlertDescription>
        </Alert>
      )}

      <p className='text-sm'>
        Cookie attuale:{' '}
        {data?.cookie ? (
          <code>{data.cookie}</code>
        ) : (
          <strong>non impostato</strong>
        )}
        {data?.cookie && data.aggiornatoIl && (
          <span className='text-muted-foreground'>
            {' '}· {t('linkedin.cookieUpdated', { date: formatDataOra(data.aggiornatoIl) })}
            {data.scadeIl && <>, {t('linkedin.cookieExpires', { date: formatDataOra(data.scadeIl) })}</>}
          </span>
        )}
      </p>
      {data?.cookie && <p className='-mt-2 text-xs text-muted-foreground'>{t('linkedin.cookieAutoRenew')}</p>}

      {data?.consumo && (
        <section aria-labelledby='linkedin-consumo-titolo' className='grid gap-4 rounded-lg border p-4'>
          <div className='grid gap-1'>
            <h4 id='linkedin-consumo-titolo' className='text-sm font-medium'>Consumo delle chiamate LinkedIn</h4>
            <p className='text-xs text-muted-foreground'>I contatori sono personali e usano la giornata e l’ora UTC.</p>
          </div>
          {data.consumo.avviso && (
            <Alert variant='destructive'>
              <AlertTriangle />
              <AlertTitle>Limite LinkedIn raggiunto</AlertTitle>
              <AlertDescription>{data.consumo.avviso}</AlertDescription>
            </Alert>
          )}
          <div className='flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted-foreground tabular-nums'>
            <span>Chiamate di rete oggi: {formatNumero(data.consumo.chiamateOggi)}</span>
            <span>Chiamate nell’ora corrente: {formatNumero(data.consumo.chiamateOra)}</span>
            <span>Altre richieste: {formatNumero(data.consumo.altreOggi)}</span>
            <span>Ora corrente: {String(data.consumo.oraUtc).padStart(2, '0')}:00–{String((data.consumo.oraUtc + 1) % 24).padStart(2, '0')}:00 UTC</span>
          </div>
          <div className='grid gap-4 sm:grid-cols-2'>
            <RigaConsumo etichetta='Elementi avviati' misura={data.consumo.elementiOggi} periodo='oggi UTC' />
            <RigaConsumo etichetta='Ricerche' misura={data.consumo.ricercheOggi} periodo='oggi UTC' />
            <RigaConsumo etichetta='Profili letti' misura={data.consumo.profiliOggi} periodo='oggi UTC' />
            <RigaConsumo etichetta='Ricerche' misura={data.consumo.ricercheOra} periodo='ora UTC corrente' />
            <RigaConsumo etichetta='Profili letti' misura={data.consumo.profiliOra} periodo='ora UTC corrente' />
          </div>
        </section>
      )}

      {!data?.cookie && data?.motivo?.includes('non si può più leggere') && (
        <Alert variant='destructive'>
          <AlertTriangle />
          <AlertTitle>Cookie salvato non più leggibile</AlertTitle>
          <AlertDescription>{data.motivo}</AlertDescription>
        </Alert>
      )}

      <div className='grid max-w-md gap-1.5'>
        <Label htmlFor='li-at'>Il tuo cookie li_at</Label>
        <PasswordInput id='li-at' value={cookie} onChange={(e) => setCookie(e.target.value)} autoComplete='off' />
        <p className='text-xs text-muted-foreground'>
          Da Chrome: accedi a LinkedIn, apri gli strumenti per sviluppatori › Applicazione › Cookie › linkedin.com e copia il valore di <code>li_at</code>.
          L'accesso automatizzato è contrario alle condizioni d'uso di LinkedIn e può portare alla restrizione dell'account.
        </p>
      </div>

      <div className='flex flex-wrap gap-2'>
        <Button onClick={() => salva.mutate(false)} disabled={!cookie || salva.isPending}>
          Salva il cookie
        </Button>
        {data?.origine === 'proprio' && (
          <Button variant='outline' onClick={() => salva.mutate(true)} disabled={salva.isPending}>
            Rimuovi il tuo cookie
          </Button>
        )}
      </div>

      <Separator className='my-6' />

      <div>
        <h4 className='text-sm font-medium'>Diagnostica</h4>
        <p className='text-xs text-muted-foreground mb-3'>Verifica che il cookie funzioni e che LinkedIn accetti la tua sessione.</p>
        <div className='grid gap-1 text-sm'>
          <div className='flex flex-wrap gap-2'>
            <span className='text-muted-foreground'>Configurato:</span>
            <span className={linkedin?.configurato ? 'text-green-700 dark:text-green-500' : 'text-destructive'}>
              {linkedin?.configurato ? 'sì — pronto per i job' : 'no — mancano i cookie'}
            </span>
          </div>
          {linkedin?.origine === 'proprio' && (
            <div className='flex flex-wrap gap-2'>
              <span className='text-muted-foreground'>Origine:</span>
              <span className='text-muted-foreground'>cookie personale (tu)</span>
            </div>
          )}
          {linkedin?.origine === null && data?.cookie && (
            <div className='flex flex-wrap gap-2'>
              <span className='text-muted-foreground'>Origine:</span>
              <span className='text-muted-foreground'>cookie di sistema (condiviso)</span>
            </div>
          )}
        </div>
        <div className='flex flex-wrap items-center gap-3 mt-4'>
          <Button onClick={() => provaLinkedIn.mutate()} disabled={provaLinkedIn.isPending}>
            {provaLinkedIn.isPending ? <Loader2 className='animate-spin' /> : <PlugZap />}
            Prova la connessione LinkedIn
          </Button>
          {provaLinkedIn.data && (
            <p className={provaLinkedIn.data.ok ? 'text-sm text-green-700 dark:text-green-500' : 'text-sm text-destructive'}>
              {provaLinkedIn.data.ok ? <CheckCircle2 className='inline size-4 mr-1' /> : <XCircle className='inline size-4 mr-1' />}
              {provaLinkedIn.data.messaggio}
              {provaLinkedIn.data.millisecondi > 0 && <span className='text-muted-foreground'> ({provaLinkedIn.data.millisecondi} ms)</span>}
            </p>
          )}
        </div>
      </div>
    </div>
  )
}

import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, CheckCircle2, Loader2, MailCheck, PauseCircle, PlayCircle, PlugZap, Search, XCircle } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { TestoConLink } from '@/components/testo-con-link'
import { formatDataOra } from '@/lib/format'
import { ContentSection } from '../components/content-section'

type DatiSharePoint = {
  configurato: boolean
  attiva: boolean
  stato: string
  motivo: string | null
  azione: string | null
  ultimoSuccesso: string | null
  ultimoControllo: string | null
  prossimoTentativo: string | null
  account: string | null
  file: string | null
  fileUrl: string | null
  segretoScade: string | null
  inRitardo: boolean
}
type DatiEngine = {
  attivo: boolean
  stato: string
  avviatoIl: string
  ultimoBattito: string | null
  giri: number
  erroriConsecutivi: number
  ultimoErrore: string | null
  ultimoErroreIl: string | null
  itemInEsecuzione: number
  itemInCoda: number
  itemInCodaPronti: number
  ultimoCompletamento: string | null
  anomalie: { codice: string; livello: string; messaggio: string }[]
}
type DatiProxyRefresh = {
  pronti: number
  candidati: number
  scartati: number
  spamhausControllati: number
  spamhausListati: number
  spamhausAttivo: boolean
  millisecondi: number
  errore: string | null
  imbuto?: string | null
}
type DatiEmail = {
  proxyPubblici: boolean
  numeroProxy: number
  smtpTimeoutSecondi: number
  diagnosticaTimeoutSecondi: number
  preparazioneProxySecondi: number
  spamhaus: { configurato: boolean; attivo: boolean; stato: string; origine: string; controllati: number; listati: number; ultimoRefresh: string | null }
  pool: {
    caricato: boolean
    pronti: number
    spamhausValidati: boolean
    ultimoTentativo: string | null
    ultimoRefresh: string | null
    refresh: DatiProxyRefresh | null
  } | null
}
type Dati = {
  engine: DatiEngine | null
  sharepoint: DatiSharePoint | null
  email: DatiEmail
  linkedin: { configurato: boolean; cookie: string | null; origine: 'proprio' | null; problema: string | null; motivo: string | null }
  llm: { configurato: boolean; provider: string | null; modello: string | null; endpoint: string | null; nome: string | null; motivo: string | null }
  ricerca: { searxng: string | null; motori: string[] }
}
type Esito = { ok: boolean; messaggio: string; millisecondi: number }
type EsitoRicerca = Esito & { query: string; motore: string; risultati: { title: string; url: string }[] }
type Pagina = {
  nome: string
  url: string
  sede: string
  settore?: string
  dipendenti?: number
  confidenza: number
  motivi: string[]
}
type EsitoPagina = Esito & {
  status?: string
  errore?: string
  paeseAtteso?: string | null
  siteStatus?: string
  webStatus?: string
  webSlugs?: string[]
  formulazioni?: string[]
  best?: Pagina | null
  alternative?: Pagina[]
}
type EsitoEmail = Esito & {
  email?: string
  esito?: string
  valida?: boolean
  confidenza?: number
  validFormat?: boolean
  domainValid?: boolean
  mxRecords?: string[]
  smtpCheck?: boolean
  smtpStatus?: string | null
  smtpClassName?: string
  isCatchall?: boolean
  guessedEmail?: string | null
  skipped?: boolean
  skipReason?: string
  error?: string
  warnings?: string[]
  timedOut?: boolean
  proxy?: {
    abilitati: boolean
    richiesti: number
    pronti: number
    preparazione?: string | null
    fallbackDiretto?: boolean
    spamhaus: { configurato: boolean; attivo: boolean; utilizzato: boolean; controllati: number; listati: number }
    refresh: DatiProxyRefresh | null
  }
  tentativi?: {
    email: string
    host: string
    port: number
    proxy: string | null
    tlsRequested: boolean
    tlsUsed: boolean
    accepted: boolean
    status: string | null
    class: string
    banner: string
  }[]
}

export function SettingsDiagnostica() {
  return (
    <ContentSection title='Diagnostica' desc='I dati di connessione in uso e le prove su richiesta: verifica email, cookie LinkedIn, modello linguistico, ricerca web e ricerca della pagina LinkedIn aziendale.'>
      <Diagnostica />
    </ContentSection>
  )
}

/** Il modello usato da «Profilo aziendale (AI)»: stato e prova di connessione. Usata nella Diagnostica e in Impostazioni › Modello AI. */
function CardModelloAi({ data, onProva, pendente, esito }: { data?: Dati; onProva: () => void; pendente: boolean; esito?: Esito }) {
  return (
    <>
  <Card>
    <CardHeader>
      <CardTitle>
        <h2>Modello AI</h2>
      </CardTitle>
      <CardDescription>
        Il modello usato da «Profilo aziendale (AI)», configurato in <em>Impostazioni › Modello AI</em>. La prova fa una richiesta
        minima al provider e misura quanto ci mette.
      </CardDescription>
    </CardHeader>
    <CardContent className='grid gap-3'>
      <Dati>
        <Coppia etichetta='Provider'>{data?.llm.provider ?? <strong>non configurato</strong>}</Coppia>
        <Coppia etichetta='Modello'>{data?.llm.modello ? <code>{data.llm.modello}</code> : <strong>non configurato</strong>}</Coppia>
        {data?.llm.endpoint && (
          <Coppia etichetta='Endpoint'>
            <code>{data.llm.endpoint}</code>
          </Coppia>
        )}
        <Coppia etichetta='Stato'>{data?.llm.configurato ? `pronto — ${data.llm.nome}` : (data?.llm.motivo ?? 'serve una chiave (Anthropic o OpenAI)')}</Coppia>
      </Dati>
      <div className='flex flex-wrap items-center gap-3'>
        <Button onClick={onProva} disabled={pendente}>
          {pendente ? <Loader2 className='animate-spin' /> : <PlugZap />}
          Prova la connessione al modello
        </Button>
        {esito && <EsitoProva esito={esito} />}
      </div>
    </CardContent>
  </Card>
    </>
  )
}

/** Stato e prova del modello AI, con i propri dati: montata nella pagina Impostazioni › Modello AI. */
export function SezioneModelloAi() {
  const { data } = useQuery({ queryKey: ['diagnostica'], queryFn: async () => (await api.get<Dati>('/diagnostica')).data })
  const provaLlm = useMutation({
    mutationFn: async () => (await api.post<Esito>('/diagnostica/llm')).data,
    onSuccess: (r) => (r.ok ? toast.success(`Modello: risposta in ${r.millisecondi} ms`) : toast.error(`Modello: ${r.messaggio}`)),
    onError: (e) => toast.error(errorMessage(e)),
  })
  return <CardModelloAi data={data} onProva={() => provaLlm.mutate()} pendente={provaLlm.isPending} esito={provaLlm.data} />
}

function Diagnostica() {
  const qc = useQueryClient()
  const { data } = useQuery({ queryKey: ['diagnostica'], queryFn: async () => (await api.get<Dati>('/diagnostica')).data })
  const { data: emailData, isLoading: emailLoading, error: emailError } = useQuery({
    queryKey: ['diagnostica-email'],
    queryFn: async () => (await api.get<DatiEmail>('/diagnostica/email')).data,
  })
  const [query, setQuery] = useState('site:linkedin.com/company paprika-software')
  const [ragione, setRagione] = useState('THRON S.p.A.')
  const [sito, setSito] = useState('https://www.thron.com')
  const [citta, setCitta] = useState('Piazzola sul Brenta')
  const [provincia, setProvincia] = useState('PD')
  const [email, setEmail] = useState('')

  const cambiaEngine = useMutation({
    mutationFn: async (attivo: boolean) => (await api.post<{ attivo: boolean }>(`/admin/engine/${attivo ? 'avvia' : 'ferma'}`)).data,
    onSuccess: (r) => {
      toast.success(r.attivo ? 'Engine dei job avviato' : 'Engine dei job fermato')
      qc.invalidateQueries({ queryKey: ['diagnostica'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const provaSharePoint = useMutation({
    mutationFn: async (): Promise<Esito> => {
      const t0 = performance.now()
      const r = (await api.post<{ riuscita: boolean; messaggio: string | null }>('/admin/sharepoint/pubblica')).data
      return { ok: r.riuscita, messaggio: r.riuscita ? 'Foglio pubblicato.' : (r.messaggio ?? 'Pubblicazione non riuscita.'), millisecondi: Math.round(performance.now() - t0) }
    },
    onSettled: () => qc.invalidateQueries({ queryKey: ['diagnostica'] }),
  })
  const provaLinkedIn = useMutation({
    mutationFn: async () => (await api.post<Esito>('/diagnostica/linkedin')).data,
    onSuccess: (r) => {
      if (r.ok) toast.success(`LinkedIn: ${r.messaggio}`)
      else toast.error(`LinkedIn: ${r.messaggio}`)
      qc.invalidateQueries({ queryKey: ['diagnostica'] })
      qc.invalidateQueries({ queryKey: ['arricchimenti', 'tipi'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const provaEmail = useMutation({
    mutationFn: async () => (await api.post<EsitoEmail>('/diagnostica/email', { email })).data,
    onSuccess: (r) => {
      if (!r.ok) toast.error(`Verifica email: ${r.messaggio}`)
      qc.invalidateQueries({ queryKey: ['diagnostica'] })
      qc.invalidateQueries({ queryKey: ['diagnostica-email'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const provaLlm = useMutation({
    mutationFn: async () => (await api.post<Esito>('/diagnostica/llm')).data,
    onSuccess: (r) => (r.ok ? toast.success(`Modello: risposta in ${r.millisecondi} ms`) : toast.error(`Modello: ${r.messaggio}`)),
    onError: (e) => toast.error(errorMessage(e)),
  })
  const provaRicerca = useMutation({
    mutationFn: async () => (await api.post<EsitoRicerca>('/diagnostica/ricerca', { query })).data,
    onError: (e) => toast.error(errorMessage(e)),
  })
  const provaPagina = useMutation({
    mutationFn: async () => (await api.post<EsitoPagina>('/diagnostica/linkedin-pagina', { ragioneSociale: ragione, sito, citta, provincia })).data,
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <div className='grid gap-4'>
      {data?.engine && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2>Engine dei job</h2>
            </CardTitle>
            <CardDescription>
              Il worker che esegue gli arricchimenti e i job pianificati. Se non vedi esecuzioni, qui trovi se il worker gira, se ha lavoro in coda e
              l'ultimo errore. Le anomalie vengono scritte anche nel Log di sistema (categoria Arricchimento).
            </CardDescription>
          </CardHeader>
          <CardContent className='grid gap-3'>
            <Dati>
              <Coppia etichetta='Stato'>
                <strong>{data.engine.stato}</strong>
                {!data.engine.attivo && <span className='text-muted-foreground'> (fermato da impostazioni oppure ANTICRM_WORKER_ENABLED=false)</span>}
              </Coppia>
              <Coppia etichetta='Ultimo battito'>{data.engine.ultimoBattito ? formatDataOra(data.engine.ultimoBattito) : 'nessuno dall’avvio'}</Coppia>
              <Coppia etichetta='In esecuzione'>{data.engine.itemInEsecuzione}</Coppia>
              <Coppia etichetta='In coda (pronti)'>{`${data.engine.itemInCoda} (${data.engine.itemInCodaPronti})`}</Coppia>
              <Coppia etichetta='Ultimo completamento'>{data.engine.ultimoCompletamento ? formatDataOra(data.engine.ultimoCompletamento) : 'mai'}</Coppia>
              <Coppia etichetta='Avviato il'>{formatDataOra(data.engine.avviatoIl)}</Coppia>
              <Coppia etichetta='Ultimo errore'>
                {data.engine.ultimoErrore
                  ? `${data.engine.ultimoErrore}${data.engine.ultimoErroreIl ? ` (${formatDataOra(data.engine.ultimoErroreIl)})` : ''}`
                  : 'nessuno'}
              </Coppia>
            </Dati>
            <div className='flex flex-wrap items-center gap-3'>
              <Button variant='destructive' onClick={() => cambiaEngine.mutate(false)} disabled={cambiaEngine.isPending || !data.engine.attivo}>
                {cambiaEngine.isPending ? <Loader2 className='animate-spin' /> : <PauseCircle />}
                Ferma engine
              </Button>
              <Button variant='outline' onClick={() => cambiaEngine.mutate(true)} disabled={cambiaEngine.isPending || data.engine.attivo}>
                {cambiaEngine.isPending ? <Loader2 className='animate-spin' /> : <PlayCircle />}
                Avvia engine
              </Button>
              <span className='text-xs text-muted-foreground'>Lo stop non annulla i job: gli elementi già in esecuzione possono concludersi.</span>
            </div>
            {data.engine.anomalie.map((a) => (
              <Alert key={a.codice} variant={a.livello === 'Errore' ? 'destructive' : 'default'}>
                <AlertTriangle />
                <AlertTitle>{a.messaggio}</AlertTitle>
              </Alert>
            ))}
          </CardContent>
        </Card>
      )}
      {data?.sharepoint && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2>SharePoint</h2>
            </CardTitle>
            <CardDescription>
              La pubblicazione del foglio Excel in SharePoint, configurata in <em>Impostazioni › SharePoint</em>. «Prova ora» esegue una pubblicazione vera
              e riporta l'esito.
            </CardDescription>
          </CardHeader>
          <CardContent className='grid gap-3'>
            <Dati>
              <Coppia etichetta='Stato'>
                {data.sharepoint.configurato ? (
                  <>
                    <strong>{data.sharepoint.stato}</strong>
                    {!data.sharepoint.attiva && <span className='text-muted-foreground'> (pubblicazione automatica spenta)</span>}
                    {data.sharepoint.inRitardo && <span className='text-destructive'> — controllo in ritardo</span>}
                  </>
                ) : (
                  <strong>non configurata</strong>
                )}
              </Coppia>
              <Coppia etichetta='Account'>{data.sharepoint.account ?? '—'}</Coppia>
              <Coppia etichetta='Foglio'>
                {data.sharepoint.fileUrl ? (
                  <a className='underline underline-offset-4' href={data.sharepoint.fileUrl} target='_blank' rel='noreferrer'>{data.sharepoint.file}</a>
                ) : (
                  (data.sharepoint.file ?? '—')
                )}
              </Coppia>
              <Coppia etichetta='Ultimo aggiornamento'>{data.sharepoint.ultimoSuccesso ? formatDataOra(data.sharepoint.ultimoSuccesso) : 'mai'}</Coppia>
              <Coppia etichetta='Prossimo tentativo'>{data.sharepoint.prossimoTentativo ? formatDataOra(data.sharepoint.prossimoTentativo) : '—'}</Coppia>
              <Coppia etichetta="Segreto dell’app">{data.sharepoint.segretoScade ? `scade il ${formatDataOra(data.sharepoint.segretoScade)}` : 'scadenza non indicata'}</Coppia>
            </Dati>
            {data.sharepoint.motivo && (
              <Alert variant='destructive'>
                <AlertTriangle />
                <AlertTitle>{data.sharepoint.motivo}</AlertTitle>
                {data.sharepoint.azione && <AlertDescription>{data.sharepoint.azione}</AlertDescription>}
              </Alert>
            )}
            <div className='flex flex-wrap items-center gap-3'>
              <Button onClick={() => provaSharePoint.mutate()} disabled={provaSharePoint.isPending || !data.sharepoint.configurato}>
                {provaSharePoint.isPending ? <Loader2 className='animate-spin' /> : <PlugZap />}
                Prova ora
              </Button>
              {provaSharePoint.data && <EsitoProva esito={provaSharePoint.data} />}
            </div>
          </CardContent>
        </Card>
      )}

      <Card>
        <CardHeader>
          <CardTitle>
            <h2>Verifica email</h2>
          </CardTitle>
          <CardDescription>
            Prova rapidamente la verifica SMTP fino a <code>RCPT TO</code> senza inviare email: non esegue catch-all o guessing. Il log mostra ogni sessione,
            il proxy utilizzato e l'ultimo refresh del pool, compresi i controlli Spamhaus quando sono attivi. Se il primo refresh è lento, la sonda usa
            temporaneamente la connessione diretta e lo segnala.
          </CardDescription>
        </CardHeader>
        <CardContent className='grid gap-3'>
          {emailLoading && <p className='text-sm text-muted-foreground'>Caricamento delle impostazioni email…</p>}
          {emailError && (
            <Alert variant='destructive'>
              <AlertTriangle />
              <AlertTitle>Impostazioni email non disponibili</AlertTitle>
              <AlertDescription>{errorMessage(emailError)}</AlertDescription>
            </Alert>
          )}
          {emailData && (
            <Dati>
              <Coppia etichetta='Proxy pubblici'>
                {emailData.proxyPubblici ? `ATTIVI · ${emailData.numeroProxy} proxy richiesti` : 'DISATTIVATI · connessione diretta'}
              </Coppia>
              <Coppia etichetta='Pool proxy'>
                {!emailData.proxyPubblici
                  ? 'non usato'
                  : emailData.pool
                    ? `${emailData.pool.pronti}/${emailData.numeroProxy} pronti${emailData.pool.ultimoRefresh ? ` · ultimo refresh ${formatDataOra(emailData.pool.ultimoRefresh)}` : ' · mai aggiornato'}`
                    : 'attivo ma non ancora preparato'}
              </Coppia>
              <Coppia etichetta='Spamhaus'>
                {emailData.spamhaus.attivo
                  ? `ATTIVO · chiave da ${emailData.spamhaus.origine} · ${emailData.spamhaus.controllati} controllati, ${emailData.spamhaus.listati} listati`
                  : emailData.spamhaus.configurato
                    ? `configurato ma disattivato · chiave da ${emailData.spamhaus.origine}`
                    : 'NON CONFIGURATO · manca la Query Key'}
              </Coppia>
              <Coppia etichetta='Timeout SMTP'>{emailData.smtpTimeoutSecondi}s per sessione</Coppia>
              <Coppia etichetta='Limite diagnostica'>{emailData.diagnosticaTimeoutSecondi}s totali · attesa pool {emailData.preparazioneProxySecondi}s</Coppia>
              {emailData.pool?.refresh && (
                <Coppia etichetta='Ultimo refresh proxy'>
                  {`${emailData.pool.refresh.candidati} candidati · ${emailData.pool.refresh.scartati} scartati · ${emailData.pool.refresh.spamhausControllati} controllati da Spamhaus`}
                  {emailData.pool.refresh.errore && <span className='text-destructive'> · {emailData.pool.refresh.errore}</span>}
                  {emailData.pool.refresh.imbuto && (
                    <span className='block text-xs text-muted-foreground'>{emailData.pool.refresh.imbuto}</span>
                  )}
                </Coppia>
              )}
            </Dati>
          )}
          <div className='grid max-w-xl gap-1.5'>
            <Label htmlFor='d-email'>Indirizzo email</Label>
            <Input id='d-email' type='email' value={email} onChange={(e) => setEmail(e.target.value)} placeholder='mario.rossi@azienda.it' />
          </div>
          <div>
            <Button onClick={() => provaEmail.mutate()} disabled={provaEmail.isPending || email.trim().length === 0}>
              {provaEmail.isPending ? <Loader2 className='animate-spin' /> : <MailCheck />}
              Verifica email
            </Button>
          </div>
          {provaEmail.error && (
            <Alert variant='destructive'>
              <AlertTriangle />
              <AlertTitle>La verifica non ha restituito una risposta</AlertTitle>
              <AlertDescription>{errorMessage(provaEmail.error)}. Se i proxy sono attivi, controlla il refresh del pool e riprova con i proxy disattivati.</AlertDescription>
            </Alert>
          )}
          {provaEmail.data && <RisultatoEmail esito={provaEmail.data} />}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>
            <h2>Sessione LinkedIn</h2>
          </CardTitle>
          <CardDescription>
            Il cookie <code>li_at</code> in uso per gli arricchimenti LinkedIn. La prova legge una pagina di controllo su LinkedIn: conferma che
            il cookie è valido adesso (o riporta quello che LinkedIn risponde).
          </CardDescription>
        </CardHeader>
        <CardContent className='grid gap-3'>
          <Dati>
            <Coppia etichetta='Cookie'>
              {data?.linkedin.cookie ? <code>{data.linkedin.cookie}</code> : <strong>non impostato</strong>}
              {data?.linkedin.origine === 'proprio' && <span className='text-muted-foreground'> (tuo, Setup › LinkedIn)</span>}
            </Coppia>
            <Coppia etichetta='Stato'>
              {data?.linkedin.configurato ? 'pronto per i job' : (data?.linkedin.motivo ?? 'nessun cookie: gli arricchimenti LinkedIn non partono')}
            </Coppia>
          </Dati>
          {data?.linkedin.problema && (
            <Alert variant='destructive'>
              <AlertTriangle />
              <AlertTitle>Ultimo problema registrato</AlertTitle>
              <AlertDescription>{data.linkedin.problema}</AlertDescription>
            </Alert>
          )}
          <div className='flex flex-wrap items-center gap-3'>
            <Button onClick={() => provaLinkedIn.mutate()} disabled={provaLinkedIn.isPending}>
              {provaLinkedIn.isPending ? <Loader2 className='animate-spin' /> : <PlugZap />}
              Prova la connessione LinkedIn
            </Button>
            {provaLinkedIn.data && <EsitoProva esito={provaLinkedIn.data} />}
          </div>
        </CardContent>
      </Card>

      <CardModelloAi data={data} onProva={() => provaLlm.mutate()} pendente={provaLlm.isPending} esito={provaLlm.data} />

      <Card>
        <CardHeader>
          <CardTitle>
            <h2>Ricerca web</h2>
          </CardTitle>
          <CardDescription>
            Il motore usato da «Trova e verifica sito aziendale», «Trova pagina LinkedIn» e «Profilo aziendale (AI)». La prova esegue davvero una ricerca e dice
            quale motore ha risposto.
          </CardDescription>
        </CardHeader>
        <CardContent className='grid gap-3'>
          <Dati>
            <Coppia etichetta='Motori in uso'>{(data?.ricerca.motori ?? []).join(' → ') || '—'}</Coppia>
            <Coppia etichetta='Istanza SearXNG'>{data?.ricerca.searxng ? <code>{data.ricerca.searxng}</code> : <span className='text-muted-foreground'>non configurata (si usano DuckDuckGo e Bing)</span>}</Coppia>
          </Dati>
          <div className='grid max-w-xl gap-1.5'>
            <Label htmlFor='d-query'>Ricerca di prova</Label>
            <Input id='d-query' value={query} onChange={(e) => setQuery(e.target.value)} />
          </div>
          <div>
            <Button onClick={() => provaRicerca.mutate()} disabled={provaRicerca.isPending || query.trim().length === 0}>
              {provaRicerca.isPending ? <Loader2 className='animate-spin' /> : <Search />}
              Prova la ricerca web
            </Button>
          </div>
          {provaRicerca.data && (
            <div className='grid gap-1 text-sm'>
              <EsitoProva esito={provaRicerca.data} />
              {provaRicerca.data.ok && (
                <ul className='grid gap-0.5 text-xs'>
                  {provaRicerca.data.risultati.map((r) => (
                    <li key={r.url}>
                      <TestoConLink testo={r.url} /> <span className='text-muted-foreground'>{r.title}</span>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          )}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>
            <h2>Ricerca pagina LinkedIn aziendale</h2>
          </CardTitle>
          <CardDescription>
            Prova la stessa sequenza dell'arricchimento «Trova pagina LinkedIn» (link sul sito → slug → ricerca web → ricerca LinkedIn →
            conferma della sede) su una ragione sociale scritta qui. Senza sito e senza città il Paese atteso non è noto: le omonime estere non
            vengono scartate.
          </CardDescription>
        </CardHeader>
        <CardContent className='grid gap-3'>
          <div className='grid gap-3 sm:grid-cols-2'>
            <div className='grid gap-1.5'>
              <Label htmlFor='d-ragione'>Ragione sociale</Label>
              <Input id='d-ragione' value={ragione} onChange={(e) => setRagione(e.target.value)} placeholder='THRON S.p.A.' />
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='d-sito'>Sito (facoltativo)</Label>
              <Input id='d-sito' value={sito} onChange={(e) => setSito(e.target.value)} placeholder='https://www.thron.com' />
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='d-citta'>Città (facoltativa)</Label>
              <Input id='d-citta' value={citta} onChange={(e) => setCitta(e.target.value)} placeholder='Piazzola sul Brenta' />
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='d-provincia'>Provincia (facoltativa)</Label>
              <Input id='d-provincia' value={provincia} onChange={(e) => setProvincia(e.target.value)} placeholder='PD' />
            </div>
          </div>
          <div>
            <Button onClick={() => provaPagina.mutate()} disabled={provaPagina.isPending || ragione.trim().length === 0}>
              {provaPagina.isPending ? <Loader2 className='animate-spin' /> : <Search />}
              Cerca la pagina LinkedIn
            </Button>
          </div>
          {provaPagina.data && <RisultatoPagina esito={provaPagina.data} />}
        </CardContent>
      </Card>
    </div>
  )
}

/** Blocco di dati: una impostazione per riga. */
function Dati({ children }: { children: React.ReactNode }) {
  return <dl className='grid gap-1 text-sm'>{children}</dl>
}

function Coppia({ etichetta, children }: { etichetta: string; children: React.ReactNode }) {
  return (
    <div className='flex flex-wrap gap-2'>
      <dt className='text-muted-foreground'>{etichetta}:</dt>
      <dd className='min-w-0 break-words'>{children}</dd>
    </div>
  )
}

function RisultatoEmail({ esito }: { esito: EsitoEmail }) {
  if (!esito.ok) {
    return (
      <div className='grid gap-2'>
        <EsitoProva esito={esito} />
        {esito.proxy && <RiepilogoProxy proxy={esito.proxy} />}
      </div>
    )
  }
  const accettata = esito.esito === 'safe' || esito.esito === 'risky'
  return (
    <div className='grid gap-2 text-sm'>
      <EsitoProva
        esito={{
          ok: accettata,
          messaggio: `${esito.email ?? 'Email'}: ${esito.messaggio}`,
          millisecondi: esito.millisecondi,
        }}
      />
      <Dati>
        <Coppia etichetta='Esito'>{esito.esito ?? '—'}{esito.valida === false ? ' · non conclusiva' : ''}</Coppia>
        <Coppia etichetta='SMTP'>
          {esito.smtpCheck ? 'RCPT accettato' : 'RCPT rifiutato o non conclusivo'}
          {esito.smtpClassName ? ` · ${esito.smtpClassName}` : ''}
          {esito.smtpStatus ? ` · ${esito.smtpStatus}` : ''}
        </Coppia>
        <Coppia etichetta='MX'>{esito.mxRecords?.join(', ') || 'nessuno'}</Coppia>
        {esito.guessedEmail && <Coppia etichetta='Variante trovata'><code>{esito.guessedEmail}</code></Coppia>}
        {esito.isCatchall && <Coppia etichetta='Catch-all'>il dominio accetta anche indirizzi casuali</Coppia>}
        {esito.proxy && <Coppia etichetta='Spamhaus'><RiepilogoProxy proxy={esito.proxy} inline /></Coppia>}
      </Dati>
      {esito.error && <p className='text-xs text-destructive'>{esito.error}</p>}
      {(esito.warnings?.length ?? 0) > 0 && <p className='text-xs text-muted-foreground'>{esito.warnings!.join(' · ')}</p>}
      {(esito.tentativi?.length ?? 0) > 0 && (
        <details className='rounded-md border p-2 text-xs' open>
          <summary className='cursor-pointer font-medium'>Log SMTP e proxy ({esito.tentativi!.length} sessioni)</summary>
          <ul className='mt-2 grid gap-1 text-muted-foreground'>
            {esito.tentativi!.map((t, i) => (
              <li key={`${t.email}-${t.host}-${i}`}>
                <code>{t.email}</code> · {t.host}:{t.port} · <strong>{t.proxy ?? 'connessione diretta'}</strong> ·{' '}
                {t.accepted ? 'accettata' : t['class']}{t.status ? ` · ${t.status}` : ''}{t.tlsUsed ? ' · TLS' : ''}
              </li>
            ))}
          </ul>
        </details>
      )}
    </div>
  )
}

function RiepilogoProxy({ proxy, inline = false }: { proxy: NonNullable<EsitoEmail['proxy']>; inline?: boolean }) {
  const statoSpamhaus = proxy.spamhaus.utilizzato ? 'usato' : proxy.spamhaus.attivo ? 'attivo ma non usato' : 'non attivo'
  const statoProxy = proxy.fallbackDiretto
    ? 'fallback diretto (pool non pronto)'
    : proxy.abilitati
      ? `${proxy.pronti}/${proxy.richiesti} proxy pronti`
      : 'connessione diretta'
  const preparazione = proxy.preparazione === 'timeout' ? ' · refresh proxy in timeout' : proxy.preparazione === 'fallita' ? ' · refresh proxy fallito' : ''
  const testo = `${statoProxy}${preparazione} · Spamhaus ${statoSpamhaus} (${proxy.spamhaus.controllati} controllati, ${proxy.spamhaus.listati} listati)`
  return inline ? <span>{testo}</span> : <p className='text-xs text-muted-foreground'>{testo}</p>
}

function RisultatoPagina({ esito }: { esito: EsitoPagina }) {
  if (!esito.ok) return <EsitoProva esito={esito} />
  return (
    <div className='grid gap-2 text-sm'>
      <EsitoProva esito={{ ok: esito.status === 'confident', messaggio: `Esito: ${esito.status ?? '—'}${esito.errore ? ` (${esito.errore})` : ''}`, millisecondi: esito.millisecondi }} />
      {esito.paeseAtteso && <p className='text-xs text-muted-foreground'>Paese atteso: {esito.paeseAtteso} · risultati dal sito: {esito.siteStatus ?? '—'} · ricerca web: {esito.webStatus ?? '—'}</p>}
      {esito.best && (
        <div className='rounded-md border p-2'>
          <p className='font-medium'>
            {esito.best.nome} <span className='text-muted-foreground'>· confidenza {esito.best.confidenza}/100</span>
          </p>
          <p className='text-xs'>
            <TestoConLink testo={esito.best.url} />
          </p>
          <p className='text-xs text-muted-foreground'>
            {[esito.best.sede, esito.best.settore, esito.best.dipendenti ? `${esito.best.dipendenti} dipendenti` : ''].filter(Boolean).join(' · ')}
          </p>
          {esito.best.motivi.length > 0 && <p className='text-xs text-muted-foreground'>Motivi: {esito.best.motivi.join(', ')}</p>}
        </div>
      )}
      {(esito.alternative?.length ?? 0) > 0 && (
        <div className='grid gap-1'>
          <p className='text-xs font-medium'>Alternative</p>
          <ul className='grid gap-0.5 text-xs'>
            {esito.alternative!.map((a) => (
              <li key={a.url}>
                <TestoConLink testo={a.url} /> <span className='text-muted-foreground'>{a.nome} · {a.confidenza}/100 {a.sede && `· ${a.sede}`}</span>
              </li>
            ))}
          </ul>
        </div>
      )}
      {(esito.formulazioni?.length ?? 0) > 0 && (
        <div className='grid gap-0.5 text-xs text-muted-foreground'>
          <p className='font-medium'>Formulazioni provate</p>
          {esito.formulazioni!.map((f) => (
            <p key={f}>• {f}</p>
          ))}
        </div>
      )}
    </div>
  )
}

function EsitoProva({ esito }: { esito: Esito }) {
  const Icona = esito.ok ? CheckCircle2 : XCircle
  return (
    <p
      className={
        esito.ok
          ? 'flex items-center gap-2 text-sm text-green-700 dark:text-green-500'
          : 'flex items-center gap-2 text-sm text-destructive'
      }
    >
      <Icona className='size-4 shrink-0' aria-hidden />
      {esito.messaggio}
      {esito.millisecondi > 0 && <span className='text-muted-foreground'>({esito.millisecondi} ms)</span>}
    </p>
  )
}

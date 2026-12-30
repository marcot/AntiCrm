import { useEffect, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import {
  AlertTriangle,
  ArrowLeft,
  Check,
  CheckCircle2,
  Copy,
  ExternalLink,
  FolderOpen,
  FolderPlus,
  Loader2,
  LogIn,
  RefreshCw,
  Unplug,
} from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { cn } from '@/lib/utils'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Separator } from '@/components/ui/separator'
import { Switch } from '@/components/ui/switch'
import {
  type Elemento,
  type Libreria,
  type Sito,
  type StatoPubblicazione,
  statoSharePointKey,
  useStatoSharePoint,
} from '@/features/sharepoint/api'
import { ContentSection } from '../components/content-section'

const nomiStato: Record<StatoPubblicazione, string> = {
  NonConfigurata: 'Non configurata',
  Ok: 'Aggiornato',
  Avviso: 'Nuovo tentativo',
  Errore: 'Fermata',
  DaRicollegare: 'Da ricollegare',
}
const frequenze = [
  [5, 'Ogni 5 minuti'],
  [15, 'Ogni 15 minuti'],
  [30, 'Ogni 30 minuti'],
  [60, 'Ogni ora'],
  [360, 'Ogni 6 ore'],
  [1440, 'Una volta al giorno'],
] as const

export function SettingsSharePoint() {
  return (
    <ContentSection
      title='SharePoint'
      desc='AntiCRM pubblica un foglio Excel in una libreria SharePoint, in sola lettura, per condividere i dati. AntiCRM resta la fonte: le modifiche fatte nel foglio vengono sovrascritte.'
    >
      <SharePoint />
    </ContentSection>
  )
}

function useRicaricaStato() {
  const qc = useQueryClient()
  return () => qc.invalidateQueries({ queryKey: statoSharePointKey })
}

function SharePoint() {
  const { data } = useStatoSharePoint()
  const ricarica = useRicaricaStato()

  // Ritorno dalla schermata di consenso Microsoft: esito nell'indirizzo, poi lo si toglie.
  useEffect(() => {
    const q = new URLSearchParams(window.location.search)
    if (!q.has('collegato') && !q.has('errore')) return
    if (q.has('collegato')) toast.success('Account Microsoft collegato')
    else toast.error(q.get('errore') ?? 'Collegamento non riuscito')
    window.history.replaceState(null, '', window.location.pathname)
    ricarica()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  if (!data)
    return <p className='text-sm text-muted-foreground'>Caricamento…</p>
  const passo = data.passo
  return (
    <div className='grid gap-4'>
      <Riepilogo />
      <PassoApp attivo={passo === 1} fatto={passo > 1} />
      <PassoAccount
        attivo={passo === 2}
        fatto={passo > 2}
        disabilitato={passo < 2}
      />
      <PassoDestinazione disabilitato={passo < 3} />
      <PassoPubblicazione disabilitato={passo < 5} />
      <Separator />
    </div>
  )
}

function Riepilogo() {
  const { data } = useStatoSharePoint()
  const ricarica = useRicaricaStato()
  const pubblica = useMutation({
    mutationFn: async () =>
      (
        await api.post<{ riuscita: boolean; messaggio: string | null }>(
          '/admin/sharepoint/pubblica'
        )
      ).data,
    onSuccess: (r) =>
      r.riuscita
        ? toast.success('Foglio pubblicato')
        : toast.error(r.messaggio ?? 'Pubblicazione non riuscita'),
    onError: (e) => toast.error(errorMessage(e)),
    onSettled: ricarica,
  })
  if (!data || (data.stato.stato === 'NonConfigurata' && !data.config.fileId))
    return null
  const s = data.stato
  const grave = s.stato === 'Errore' || s.stato === 'DaRicollegare'
  return (
    <Card>
      <CardHeader>
        <CardTitle className='flex flex-wrap items-center gap-2'>
          <h2>Stato</h2>
          <Badge
            variant={
              grave ? 'destructive' : s.stato === 'Ok' ? 'default' : 'secondary'
            }
          >
            {nomiStato[s.stato]}
          </Badge>
          {!data.config.attiva && (
            <Badge variant='outline'>Pubblicazione automatica spenta</Badge>
          )}
        </CardTitle>
        <CardDescription>
          {data.config.fileNome ? (
            <>
              Foglio <strong>{data.config.fileNome}</strong> in{' '}
              {data.config.siteNome} › {data.config.driveNome}
              {data.config.cartellaPercorso}
              {data.config.fileUrl && (
                <a
                  className='ms-2 inline-flex items-center gap-1 underline underline-offset-4'
                  href={data.config.fileUrl}
                  target='_blank'
                  rel='noreferrer'
                >
                  Apri <ExternalLink className='size-3' aria-hidden />
                </a>
              )}
            </>
          ) : (
            'Nessun foglio scelto.'
          )}
        </CardDescription>
      </CardHeader>
      <CardContent className='grid gap-3'>
        {(grave || s.inRitardo || s.stato === 'Avviso') && (
          <Alert variant={grave ? 'destructive' : undefined}>
            <AlertTriangle />
            <AlertTitle>
              {s.motivo ??
                (s.inRitardo
                  ? 'Il controllo periodico è fermo da troppo tempo'
                  : 'Pubblicazione da ritentare')}
            </AlertTitle>
            <AlertDescription>
              {s.azione && <strong>{s.azione}. </strong>}
              {s.anomaliaDal && `Dal ${formatDataOra(s.anomaliaDal)}. `}
              {s.prossimoTentativo &&
                `Prossimo tentativo: ${formatDataOra(s.prossimoTentativo)}. `}
              I dettagli tecnici sono nel Log di sistema (categoria SharePoint).
            </AlertDescription>
          </Alert>
        )}
        <dl className='grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm'>
          <dt className='text-muted-foreground'>Account</dt>
          <dd>
            {data.account?.email ?? data.account?.nome ?? 'non collegato'}
          </dd>
          <dt className='text-muted-foreground'>Ultima pubblicazione</dt>
          <dd>
            {s.ultimoSuccesso
              ? `${formatDataOra(s.ultimoSuccesso)} · ${s.righe} aziende · ${s.durataMs} ms`
              : 'mai'}
          </dd>
          <dt className='text-muted-foreground'>Ultimo controllo</dt>
          <dd>{s.ultimoControllo ? formatDataOra(s.ultimoControllo) : '—'}</dd>
        </dl>
        <div>
          <Button
            variant='outline'
            onClick={() => pubblica.mutate()}
            disabled={pubblica.isPending || !data.config.fileId}
          >
            {pubblica.isPending ? (
              <Loader2 className='animate-spin' />
            ) : (
              <RefreshCw />
            )}
            Pubblica ora
          </Button>
        </div>
      </CardContent>
    </Card>
  )
}

function Passo({
  numero,
  titolo,
  fatto,
  disabilitato,
  children,
}: {
  numero: number
  titolo: string
  fatto?: boolean
  disabilitato?: boolean
  children: React.ReactNode
}) {
  return (
    <Card className={cn(disabilitato && 'opacity-60')}>
      <CardHeader>
        <CardTitle className='flex items-center gap-2'>
          <span
            className={cn(
              'flex size-6 items-center justify-center rounded-full border text-xs',
              fatto && 'border-primary bg-primary text-primary-foreground'
            )}
            aria-hidden
          >
            {fatto ? <Check className='size-3.5' /> : numero}
          </span>
          <h2>{titolo}</h2>
          {fatto && <span className='sr-only'>(completato)</span>}
        </CardTitle>
      </CardHeader>
      <CardContent className='grid gap-3'>
        {disabilitato ? (
          <p className='text-sm text-muted-foreground'>
            Completa il passo precedente.
          </p>
        ) : (
          children
        )}
      </CardContent>
    </Card>
  )
}

function PassoApp({ attivo, fatto }: { attivo: boolean; fatto: boolean }) {
  const { data } = useStatoSharePoint()
  const ricarica = useRicaricaStato()
  const [tenant, setTenant] = useState<string | null>(null)
  const [client, setClient] = useState<string | null>(null)
  const [segreto, setSegreto] = useState('')
  const [scade, setScade] = useState<string | null>(null)
  const c = data?.config
  const salva = useMutation({
    mutationFn: async () =>
      api.put('/admin/sharepoint/app', {
        tenantId: tenant ?? c?.tenantId ?? '',
        clientId: client ?? c?.clientId ?? '',
        segreto: segreto || null,
        segretoScade: (scade ?? c?.segretoScade?.slice(0, 10)) || null,
      }),
    onSuccess: () => {
      toast.success('Dati dell’app salvati')
      setSegreto('')
    },
    onError: (e) => toast.error(errorMessage(e)),
    onSettled: ricarica,
  })
  if (!data || !c) return null
  return (
    <Passo
      numero={1}
      titolo='App registrata in Microsoft Entra ID'
      fatto={fatto}
    >
      <p className='text-sm text-muted-foreground'>
        I dati li fornisce l’IT dell’azienda. Servono permessi delegati
        Files.ReadWrite.All, Sites.Read.All, offline_access e User.Read.
      </p>
      <div className='grid gap-1.5'>
        <Label>URI di reindirizzamento da dare all’IT</Label>
        <div className='flex items-center gap-2'>
          <code className='min-w-0 flex-1 rounded bg-muted px-2 py-1 text-xs [overflow-wrap:anywhere]'>
            {data.redirectUri}
          </code>
          <Button
            type='button'
            size='icon'
            variant='outline'
            aria-label='Copia l’URI di reindirizzamento'
            onClick={() =>
              navigator.clipboard
                ?.writeText(data.redirectUri)
                .then(() => toast.success('Copiato'))
            }
          >
            <Copy />
          </Button>
        </div>
        {!data.httpsOk && (
          <p className='text-xs text-destructive'>
            L’indirizzo di AntiCRM (APP_BASE_URL) non è HTTPS: Microsoft lo
            accetta solo per localhost. Correggilo prima di collegare l’account.
          </p>
        )}
      </div>
      <div className='grid gap-1.5'>
        <Label htmlFor='sp-tenant'>Tenant ID</Label>
        <Input
          id='sp-tenant'
          value={tenant ?? c.tenantId ?? ''}
          onChange={(e) => setTenant(e.target.value)}
          autoComplete='off'
        />
      </div>
      <div className='grid gap-1.5'>
        <Label htmlFor='sp-client'>Client ID (ID applicazione)</Label>
        <Input
          id='sp-client'
          value={client ?? c.clientId ?? ''}
          onChange={(e) => setClient(e.target.value)}
          autoComplete='off'
          placeholder='xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx'
        />
      </div>
      <div className='grid gap-1.5'>
        <Label htmlFor='sp-segreto'>Segreto client</Label>
        <Input
          id='sp-segreto'
          type='password'
          value={segreto}
          onChange={(e) => setSegreto(e.target.value)}
          autoComplete='new-password'
          placeholder={
            c.segretoImpostato
              ? '•••••••• impostato (lascia vuoto per non cambiarlo)'
              : 'Valore del segreto'
          }
        />
      </div>
      <div className='grid gap-1.5'>
        <Label htmlFor='sp-scade'>Scadenza del segreto (facoltativa)</Label>
        <Input
          id='sp-scade'
          type='date'
          className='max-w-48'
          value={scade ?? c.segretoScade?.slice(0, 10) ?? ''}
          onChange={(e) => setScade(e.target.value)}
        />
        <p className='text-xs text-muted-foreground'>
          AntiCRM avvisa gli amministratori 30 giorni prima.
        </p>
      </div>
      <div>
        <Button onClick={() => salva.mutate()} disabled={salva.isPending}>
          {attivo ? 'Salva e continua' : 'Salva'}
        </Button>
      </div>
    </Passo>
  )
}

function PassoAccount({
  attivo,
  fatto,
  disabilitato,
}: {
  attivo: boolean
  fatto: boolean
  disabilitato: boolean
}) {
  const { data } = useStatoSharePoint()
  const ricarica = useRicaricaStato()
  const accedi = useMutation({
    mutationFn: async () =>
      (await api.post<{ url: string }>('/admin/sharepoint/accedi')).data,
    onSuccess: (r) => {
      window.location.href = r.url
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const scollega = useMutation({
    mutationFn: async () => api.delete('/admin/sharepoint/account'),
    onSuccess: () =>
      toast.success('Account scollegato: la pubblicazione è spenta'),
    onError: (e) => toast.error(errorMessage(e)),
    onSettled: ricarica,
  })
  if (!data) return null
  const daRicollegare = data.stato.stato === 'DaRicollegare'
  return (
    <Passo
      numero={2}
      titolo='Accedi con Microsoft'
      fatto={fatto && !daRicollegare}
      disabilitato={disabilitato}
    >
      <p className='text-sm text-muted-foreground'>
        Il foglio viene scritto con l’account che colleghi: nella cronologia
        delle versioni di SharePoint comparirà il suo nome. Meglio un account di
        servizio dedicato (per esempio anticrm@azienda.it) che una persona.
      </p>
      {data.account && (
        <p className='flex items-center gap-2 text-sm'>
          <CheckCircle2 className='size-4 text-primary' aria-hidden />
          Collegato come{' '}
          <strong>{data.account.email ?? data.account.nome}</strong>
        </p>
      )}
      <div className='flex flex-wrap gap-2'>
        <Button
          onClick={() => accedi.mutate()}
          disabled={accedi.isPending}
          variant={attivo || daRicollegare ? 'default' : 'outline'}
        >
          {accedi.isPending ? <Loader2 className='animate-spin' /> : <LogIn />}
          {data.account ? 'Ricollega l’account' : 'Accedi con Microsoft'}
        </Button>
        {data.account && (
          <Button
            variant='ghost'
            onClick={() => scollega.mutate()}
            disabled={scollega.isPending}
          >
            <Unplug />
            Scollega
          </Button>
        )}
      </div>
    </Passo>
  )
}

type Cartella = { id: string | null; nome: string }
const ultima = (p: Cartella[]) => p[p.length - 1]

function PassoDestinazione({ disabilitato }: { disabilitato: boolean }) {
  const { data } = useStatoSharePoint()
  const ricarica = useRicaricaStato()
  const [ricerca, setRicerca] = useState('')
  const [siti, setSiti] = useState<Sito[] | null>(null)
  const [sito, setSito] = useState<Sito | null>(null)
  const [librerie, setLibrerie] = useState<Libreria[] | null>(null)
  const [libreria, setLibreria] = useState<Libreria | null>(null)
  const [percorso, setPercorso] = useState<Cartella[]>([])
  const [elementi, setElementi] = useState<Elemento[] | null>(null)
  const [nuovaCartella, setNuovaCartella] = useState('')
  const [nomeNuovo, setNomeNuovo] = useState('AntiCRM-aziende.xlsx')
  const [cartellaScelta, setCartellaScelta] = useState(false)
  const [errore, setErrore] = useState<string | null>(null)

  const cerca = useMutation({
    mutationFn: async () =>
      (
        await api.get<Sito[]>('/admin/sharepoint/siti', {
          params: { q: ricerca },
        })
      ).data,
    onSuccess: (r) => {
      setSiti(r)
      setErrore(null)
    },
    onError: (e) => setErrore(errorMessage(e)),
  })
  const apriSito = useMutation({
    mutationFn: async (s: Sito) =>
      (
        await api.get<Libreria[]>('/admin/sharepoint/librerie', {
          params: { siteId: s.id },
        })
      ).data,
    onSuccess: (r) => {
      setLibrerie(r)
      setErrore(null)
    },
    onError: (e) => setErrore(errorMessage(e)),
  })
  const apriCartella = useMutation({
    mutationFn: async ({ drive, id }: { drive: string; id: string | null }) =>
      (
        await api.get<Elemento[]>('/admin/sharepoint/cartella', {
          params: { driveId: drive, parentId: id ?? undefined },
        })
      ).data,
    onSuccess: (r) => {
      setElementi(r)
      setErrore(null)
    },
    onError: (e) => setErrore(errorMessage(e)),
  })
  const creaCartella = useMutation({
    mutationFn: async () =>
      (
        await api.post<Elemento>('/admin/sharepoint/cartella', {
          driveId: libreria!.id,
          parentId: ultima(percorso)?.id ?? null,
          nome: nuovaCartella,
        })
      ).data,
    onSuccess: (c) => {
      setNuovaCartella('')
      entra({ id: c.id, nome: c.nome })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const destinazione = () => ({
    siteId: sito!.id,
    siteNome: sito!.nome,
    driveId: libreria!.id,
    driveNome: libreria!.nome,
    cartellaId: ultima(percorso)?.id ?? null,
    cartellaPercorso: '/' + percorso.map((p) => p.nome).join('/'),
  })
  const scegli = useMutation({
    mutationFn: async (fileId: string) =>
      (
        await api.post('/admin/sharepoint/file/scegli', {
          ...destinazione(),
          fileId,
        })
      ).data,
    onSuccess: () => {
      toast.success('Foglio scelto')
      setErrore(null)
    },
    onError: (e) => setErrore(errorMessage(e)),
    onSettled: ricarica,
  })
  const crea = useMutation({
    mutationFn: async () =>
      (
        await api.post('/admin/sharepoint/file/crea', {
          ...destinazione(),
          nome: nomeNuovo,
        })
      ).data,
    onSuccess: () => {
      toast.success('Foglio creato nella cartella')
      setErrore(null)
    },
    onError: (e) => setErrore(errorMessage(e)),
    onSettled: ricarica,
  })

  function entra(c: Cartella) {
    const nuovo = [...percorso, c]
    setPercorso(nuovo)
    apriCartella.mutate({ drive: libreria!.id, id: c.id })
  }
  function indietro() {
    const nuovo = percorso.slice(0, -1)
    setPercorso(nuovo)
    apriCartella.mutate({ drive: libreria!.id, id: ultima(nuovo)?.id ?? null })
  }

  if (!data) return null
  const c = data.config
  const scelto = !!c.fileId
  return (
    <Passo
      numero={3}
      titolo='Sito, cartella e foglio'
      fatto={scelto}
      disabilitato={disabilitato}
    >
      {scelto && (
        <p className='flex items-center gap-2 text-sm'>
          <CheckCircle2 className='size-4 text-primary' aria-hidden />
          <span>
            {c.siteNome} › {c.driveNome}
            {c.cartellaPercorso} › <strong>{c.fileNome}</strong>
          </span>
        </p>
      )}
      {errore && (
        <Alert variant='destructive'>
          <AlertTriangle />
          <AlertDescription>{errore}</AlertDescription>
        </Alert>
      )}

      {!sito && (
        <div className='grid gap-2'>
          <Label htmlFor='sp-sito'>Cerca il sito SharePoint</Label>
          <form
            className='flex gap-2'
            onSubmit={(e) => {
              e.preventDefault()
              cerca.mutate()
            }}
          >
            <Input
              id='sp-sito'
              value={ricerca}
              onChange={(e) => setRicerca(e.target.value)}
              placeholder='Nome del sito (vuoto = tutti)'
            />
            <Button type='submit' disabled={cerca.isPending}>
              {cerca.isPending ? <Loader2 className='animate-spin' /> : 'Cerca'}
            </Button>
          </form>
          <Elenco
            vuoto='Nessun sito trovato.'
            voci={siti?.map((s) => ({
              chiave: s.id,
              titolo: s.nome,
              sotto: s.url,
              azione: () => {
                setSito(s)
                setLibrerie(null)
                apriSito.mutate(s)
              },
            }))}
          />
        </div>
      )}

      {sito && !libreria && (
        <div className='grid gap-2'>
          <p className='text-sm'>
            Sito <strong>{sito.nome}</strong> · scegli la libreria
          </p>
          <Elenco
            vuoto={apriSito.isPending ? 'Caricamento…' : 'Nessuna libreria.'}
            voci={librerie?.map((l) => ({
              chiave: l.id,
              titolo: l.nome,
              sotto: l.url,
              azione: () => {
                setLibreria(l)
                setPercorso([])
                setCartellaScelta(false)
                apriCartella.mutate({ drive: l.id, id: null })
              },
            }))}
          />
          <div>
            <Button
              variant='ghost'
              size='sm'
              onClick={() => {
                setSito(null)
                setLibrerie(null)
              }}
            >
              <ArrowLeft />
              Cambia sito
            </Button>
          </div>
        </div>
      )}

      {sito && libreria && !cartellaScelta && (
        <div className='grid gap-2'>
          <p className='text-sm'>
            <FolderOpen className='me-1 inline size-4' aria-hidden />
            {sito.nome} › {libreria.nome}
            {percorso.map((p) => ` › ${p.nome}`).join('')}
          </p>
          <Elenco
            vuoto={
              apriCartella.isPending ? 'Caricamento…' : 'Nessuna sottocartella.'
            }
            voci={elementi
              ?.filter((x) => x.cartella)
              .map((x) => ({
                chiave: x.id,
                titolo: x.nome,
                azione: () => entra({ id: x.id, nome: x.nome }),
              }))}
          />
          <form
            className='flex gap-2'
            onSubmit={(e) => {
              e.preventDefault()
              if (nuovaCartella.trim()) creaCartella.mutate()
            }}
          >
            <Input
              aria-label='Nome della nuova cartella'
              value={nuovaCartella}
              onChange={(e) => setNuovaCartella(e.target.value)}
              placeholder='Nuova cartella qui'
            />
            <Button
              type='submit'
              variant='outline'
              disabled={creaCartella.isPending || !nuovaCartella.trim()}
            >
              <FolderPlus />
              Crea
            </Button>
          </form>
          <div className='flex flex-wrap gap-2'>
            {percorso.length > 0 ? (
              <Button variant='ghost' size='sm' onClick={indietro}>
                <ArrowLeft />
                Su di un livello
              </Button>
            ) : (
              <Button
                variant='ghost'
                size='sm'
                onClick={() => {
                  setLibreria(null)
                  setElementi(null)
                }}
              >
                <ArrowLeft />
                Cambia libreria
              </Button>
            )}
            <Button onClick={() => setCartellaScelta(true)}>
              Usa questa cartella
            </Button>
          </div>
        </div>
      )}

      {sito && libreria && cartellaScelta && (
        <div className='grid gap-3'>
          <p className='text-sm'>
            Cartella{' '}
            <strong>
              {sito.nome} › {libreria.nome}
              {percorso.map((p) => ` › ${p.nome}`).join('')}
            </strong>{' '}
            <Button
              variant='link'
              className='h-auto p-0'
              onClick={() => setCartellaScelta(false)}
            >
              cambia
            </Button>
          </p>
          {(elementi?.filter((x) => !x.cartella).length ?? 0) > 0 && (
            <div className='grid gap-1.5'>
              <Label>
                Usa un foglio esistente (deve avere il formato previsto)
              </Label>
              <Elenco
                vuoto=''
                voci={elementi
                  ?.filter((x) => !x.cartella)
                  .map((x) => ({
                    chiave: x.id,
                    titolo: x.nome,
                    sotto: x.modificatoDa
                      ? `modificato da ${x.modificatoDa}`
                      : null,
                    azione: () => scegli.mutate(x.id),
                    etichetta: 'Usa questo',
                  }))}
              />
            </div>
          )}
          <div className='grid gap-1.5'>
            <Label htmlFor='sp-nuovo'>
              Oppure crea un nuovo foglio nel formato previsto
            </Label>
            <form
              className='flex gap-2'
              onSubmit={(e) => {
                e.preventDefault()
                crea.mutate()
              }}
            >
              <Input
                id='sp-nuovo'
                value={nomeNuovo}
                onChange={(e) => setNomeNuovo(e.target.value)}
              />
              <Button
                type='submit'
                disabled={crea.isPending || !nomeNuovo.trim()}
              >
                {crea.isPending ? <Loader2 className='animate-spin' /> : 'Crea'}
              </Button>
            </form>
            <p className='text-xs text-muted-foreground'>
              Se nella cartella esiste già un file con questo nome, non viene
              mai sostituito.
            </p>
          </div>
        </div>
      )}
    </Passo>
  )
}

type VoceElenco = {
  chiave: string
  titolo: string
  sotto?: string | null
  azione: () => void
  etichetta?: string
}

function Elenco({ voci, vuoto }: { voci?: VoceElenco[]; vuoto: string }) {
  if (!voci) return null
  if (voci.length === 0)
    return vuoto ? (
      <p className='text-sm text-muted-foreground'>{vuoto}</p>
    ) : null
  return (
    <ul className='divide-y rounded-md border'>
      {voci.map((v) => (
        <li key={v.chiave}>
          <button
            type='button'
            onClick={v.azione}
            className='flex w-full items-center justify-between gap-3 px-3 py-2 text-start text-sm hover:bg-accent/50 focus-visible:bg-accent/50'
          >
            <span className='min-w-0'>
              <span className='block [overflow-wrap:anywhere]'>{v.titolo}</span>
              {v.sotto && (
                <span className='block text-xs [overflow-wrap:anywhere] text-muted-foreground'>
                  {v.sotto}
                </span>
              )}
            </span>
            <span className='shrink-0 text-xs text-primary'>
              {v.etichetta ?? 'Scegli'}
            </span>
          </button>
        </li>
      ))}
    </ul>
  )
}

function PassoPubblicazione({ disabilitato }: { disabilitato: boolean }) {
  const { data } = useStatoSharePoint()
  const ricarica = useRicaricaStato()
  const [frequenza, setFrequenza] = useState<number | null>(null)
  const [attiva, setAttiva] = useState<boolean | null>(null)
  const [escluse, setEscluse] = useState<string[] | null>(null)
  const salva = useMutation({
    mutationFn: async () =>
      api.put('/admin/sharepoint/impostazioni', {
        frequenzaMinuti: frequenza ?? data!.config.frequenzaMinuti,
        attiva: attiva ?? data!.config.attiva,
        colonneEscluse:
          escluse ?? data!.colonne.filter((c) => !c.inclusa).map((c) => c.id),
      }),
    onSuccess: () => toast.success('Impostazioni salvate'),
    onError: (e) => toast.error(errorMessage(e)),
    onSettled: ricarica,
  })
  if (!data) return null
  const f = frequenza ?? data.config.frequenzaMinuti
  const acceso = attiva ?? data.config.attiva
  const esc = escluse ?? data.colonne.filter((c) => !c.inclusa).map((c) => c.id)
  return (
    <Passo
      numero={4}
      titolo='Pubblicazione automatica'
      fatto={data.config.attiva}
      disabilitato={disabilitato}
    >
      <label className='flex items-center gap-2 text-sm'>
        <Switch
          checked={acceso}
          onCheckedChange={setAttiva}
          aria-label='Pubblicazione automatica'
        />
        Aggiorna il foglio da solo quando i dati cambiano
      </label>
      <div className='grid gap-1.5'>
        <Label htmlFor='sp-freq'>Al massimo</Label>
        <Select
          value={String(f)}
          onValueChange={(v) => setFrequenza(Number(v))}
        >
          <SelectTrigger id='sp-freq' className='w-56'>
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {frequenze.map(([m, e]) => (
              <SelectItem key={m} value={String(m)}>
                {e}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <p className='text-xs text-muted-foreground'>
          Dopo una modifica AntiCRM aspetta qualche minuto, così più modifiche
          vicine diventano una sola pubblicazione.
        </p>
      </div>
      <fieldset className='grid gap-1.5'>
        <legend className='mb-1 text-sm font-medium'>Colonne del foglio</legend>
        <p className='text-xs text-muted-foreground'>
          Il foglio contiene dati personali dei contatti: togli le colonne che
          non servono a chi lo legge.
        </p>
        <div className='grid gap-1.5 sm:grid-cols-2'>
          {data.colonne.map((c) => (
            <label key={c.id} className='flex items-center gap-2 text-sm'>
              <Checkbox
                checked={!esc.includes(c.id)}
                disabled={c.obbligatoria}
                onCheckedChange={(v) =>
                  setEscluse(v ? esc.filter((x) => x !== c.id) : [...esc, c.id])
                }
              />
              {c.intestazione}
              {c.obbligatoria && (
                <span className='text-xs text-muted-foreground'>(sempre)</span>
              )}
            </label>
          ))}
        </div>
      </fieldset>
      <div>
        <Button onClick={() => salva.mutate()} disabled={salva.isPending}>
          Salva
        </Button>
      </div>
    </Passo>
  )
}

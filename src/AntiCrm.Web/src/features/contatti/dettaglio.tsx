import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  AlertTriangle,
  Mail,
  MailX,
  Pencil,
  Trash2,
  UserRound,
  PenLine,
  Search,
  Send,
  Star,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe } from '@/stores/auth-store'
import {
  api,
  errorMessage,
  fieldErrors,
  type AziendaDettaglio,
  type ContattoDettaglio,
} from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { useTitoloPagina } from '@/hooks/use-titolo-pagina'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { ActionTooltip } from '@/components/action-tooltip'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/layout/page-header'
import {
  barraScheda,
  testataScheda,
  titoloScheda,
} from '@/components/layout/testata-scheda'
import { LinkedInIcon } from '@/components/linkedin-icon'
import {
  AzioniArricchimento,
  ProposteRiquadro,
} from '@/features/arricchimento/azioni'
import { ArricchimentiInCorso } from '@/features/arricchimento/pannello'
import { Errore } from '@/features/aziende/dettaglio'
import { AzioniRecordButtons } from '@/features/azioni/action-buttons'
import {
  AggiungiListaEsclusione,
  BannerContattabilita,
  useContattabilita,
} from '@/features/blacklist/blacklist'
import { EditorHtmlVisuale } from '@/features/email-templates/editor-html-visuale'
import {
  etichetteTipoAzienda,
  isTipoAzienda,
  risolviTemplate,
  templatePredefinito,
  type EmailTemplate,
} from '@/features/email-templates/model'
import {
  aggiungiCampiCalcolati,
  useCampiCalcolati,
  valoriCalcolatiDa,
} from '@/features/entita/campi-calcolati'
import { CampiForm, valoriDa } from '@/features/entita/campi-form'
import { CopiaEmail } from '@/features/entita/copia-email'
import { useSezioniContatto } from '@/features/entita/definizioni'
import {
  disponiRelazioni,
  disponiSezioni,
  useLayoutUtente,
} from '@/features/entita/layout'
import { QualificaBadge } from '@/features/entita/qualifica-badge'
import {
  CampiScheda,
  CampoScheda,
  PannelloScheda,
  Riepilogo,
} from '@/features/entita/scheda'
import { AuditBox, Storico } from '@/features/entita/storico'
import { BloccoOdooPersona } from '@/features/odoo/blocco-persona'
import { useRelazioniInEntrata } from '@/features/oggetti/api'
import { NuovoRecordButton } from '@/features/oggetti/pagine'
import { RelazioniCard, RelazioniGriglia } from '@/features/oggetti/relazioni'

export function ContattoPage({ id }: { id: number }) {
  const contattabilita = useContattabilita('contatti', id)
  const bloccatoContatto = contattabilita.data?.contattabile === false
  const qc = useQueryClient()
  const me = useMe()
  const { t } = useI18n()
  const navigate = useNavigate()
  const sezioni = useSezioniContatto()
  const { groups: relazioniInEntrata } = useRelazioniInEntrata('contatto', null)
  const { data: calcolati } = useCampiCalcolati('Contatto', id)
  const righeCalcolate = calcolati?.righe
  const sezioniConCalcolati = useMemo(
    () => aggiungiCampiCalcolati(sezioni, righeCalcolate),
    [sezioni, righeCalcolate]
  )
  const { data: layoutContatto } = useLayoutUtente('contatto')
  const { tab: relazioniTab, scheda: relazioniScheda } = useMemo(
    () => disponiRelazioni(relazioniInEntrata, layoutContatto),
    [relazioniInEntrata, layoutContatto]
  )
  const sezioniDisposte = useMemo(
    () =>
      sezioniConCalcolati &&
      disponiSezioni(
        sezioniConCalcolati,
        layoutContatto,
        t('objectManager.layoutAltriCampi')
      ),
    [sezioniConCalcolati, layoutContatto, t]
  )
  const [modifica, setModifica] = useState(false)
  const [elimina, setElimina] = useState<'normale' | 'gdpr' | null>(null)
  const [emailDaEscludere, setEmailDaEscludere] = useState(false)
  const [bozzaAperta, setBozzaAperta] = useState(false)
  const [bozzaTemplateId, setBozzaTemplateId] = useState('manuale')
  const [bozzaOggetto, setBozzaOggetto] = useState('')
  const [bozzaCorpo, setBozzaCorpo] = useState('')
  // Status Office 365 per la creazione bozze
  const { data: office365Data } = useQuery({
    queryKey: ['auth', 'office365'],
    queryFn: async () => (await api.get('/email')).data,
  })
  const office365Collegato = office365Data?.collegato === true
  // L'Admin consente l'invio diretto: accanto alla bozza compare «Invia ora».
  const invioDiretto = office365Data?.invioDiretto === true
  const [confermaInvio, setConfermaInvio] = useState(false)
  // Il dialog è lo stesso: la penna lo apre per la bozza, l'aereo per l'invio.
  const [modoInvio, setModoInvio] = useState(false)
  const motiviOffice365: {
    codice: string
    messaggio: string
    dettagli: string
  }[] = office365Data?.motivi ?? []
  const [bozzaErrore, setBozzaErrore] = useState<string | null>(null)
  const [bozzaEditorKey, setBozzaEditorKey] = useState(0)
  // Come sul server: la firma dell'utente segue il corpo dopo un separatore.
  const firmaBozza: string = office365Data?.firma ?? ''
  const anteprimaBozza = firmaBozza.trim()
    ? `${bozzaCorpo}<br>${firmaBozza}`
    : bozzaCorpo

  const creaBozza = useMutation({
    mutationFn: async ({
      a,
      oggetto,
      body,
      templateId,
    }: {
      a: string
      oggetto: string
      body: string
      templateId?: number
    }) =>
      (
        await api.post<{
          webUrl: string
          messageId: string
          qualificaAggiornata?: boolean
        }>('/email/bozza', {
          a,
          oggetto,
          body,
          aziendaId: c?.azienda.id,
          contattoId: id,
          templateId,
        })
      ).data,
    onSuccess: (r) => {
      setBozzaErrore(null)
      setBozzaAperta(false)
      window.open(r.webUrl, '_blank', 'noopener,noreferrer')
      toast.success(
        r.qualificaAggiornata
          ? 'Bozza creata in Outlook: azienda segnata come «Creata la bozza email»'
          : 'Bozza creata in Outlook'
      )
      if (r.qualificaAggiornata) {
        qc.invalidateQueries({ queryKey: ['contatto'] })
        qc.invalidateQueries({ queryKey: ['azienda'] })
        qc.invalidateQueries({ queryKey: ['campi-calcolati', 'Contatto', id] })
        qc.invalidateQueries({ queryKey: ['lista'] })
      }
      qc.invalidateQueries({ queryKey: ['storico'] })
    },
    onError: (e) => {
      const msg = errorMessage(e)
      const dettagli = (e as { response?: { data?: { dettagli?: string } } })
        ?.response?.data?.dettagli
      setBozzaErrore(dettagli ? `${msg} — ${dettagli}` : msg)
      if (msg.includes('non è abilitata')) {
        toast.error("Le bozze email non sono configurate dall'amministratore")
      } else {
        toast.error(msg)
      }
    },
  })
  const inviaEmail = useMutation({
    mutationFn: async ({
      a,
      oggetto,
      body,
      templateId,
    }: {
      a: string
      oggetto: string
      body: string
      templateId?: number
    }) =>
      (
        await api.post<{ inviata: boolean; qualificaAggiornata?: boolean }>(
          '/email/invia',
          {
            a,
            oggetto,
            body,
            aziendaId: c?.azienda.id,
            contattoId: id,
            templateId,
          }
        )
      ).data,
    onSuccess: (r) => {
      setBozzaErrore(null)
      setConfermaInvio(false)
      setBozzaAperta(false)
      toast.success(
        r.qualificaAggiornata
          ? 'Email inviata da Outlook: azienda segnata come «Contattato via email»'
          : 'Email inviata da Outlook'
      )
      if (r.qualificaAggiornata) {
        qc.invalidateQueries({ queryKey: ['contatto'] })
        qc.invalidateQueries({ queryKey: ['azienda'] })
        qc.invalidateQueries({ queryKey: ['campi-calcolati', 'Contatto', id] })
        qc.invalidateQueries({ queryKey: ['lista'] })
      }
      qc.invalidateQueries({ queryKey: ['storico'] })
    },
    onError: (e) => {
      setConfermaInvio(false)
      const msg = errorMessage(e)
      const dettagli = (e as { response?: { data?: { dettagli?: string } } })
        ?.response?.data?.dettagli
      setBozzaErrore(dettagli ? `${msg} — ${dettagli}` : msg)
      toast.error(msg)
    },
  })
  const {
    data: c,
    isLoading,
    error,
  } = useQuery({
    queryKey: ['contatto', id],
    queryFn: async () =>
      (await api.get<ContattoDettaglio>(`/contatti/${id}`)).data,
  })
  const { data: azienda } = useQuery({
    queryKey: ['azienda', c?.azienda.id, 'email-template-context'],
    enabled: !!c?.azienda.id,
    queryFn: async () =>
      (await api.get<AziendaDettaglio>(`/aziende/${c!.azienda.id}`)).data,
  })
  const { data: templates = [] } = useQuery({
    queryKey: ['email-templates'],
    queryFn: async () =>
      (await api.get<EmailTemplate[]>('/email-templates')).data,
  })
  const rawTipoAzienda =
    typeof azienda?.campi.tipoAzienda === 'string'
      ? azienda.campi.tipoAzienda
      : null
  const tipoAzienda = isTipoAzienda(rawTipoAzienda) ? rawTipoAzienda : null
  const valoriTemplate = useMemo(
    () => ({
      nome: c?.campi.nome as string | null | undefined,
      cognome: c?.campi.cognome as string | null | undefined,
      azienda: c?.azienda.ragioneSociale,
      email: c?.campi.email as string | null | undefined,
    }),
    [c]
  )
  const valori = useMemo(
    () =>
      c
        ? {
            ...valoriDa(c.campi, c.customFields),
            ...valoriCalcolatiDa(righeCalcolate),
          }
        : {},
    [c, righeCalcolate]
  )
  const apriEmail = (invio: boolean) => {
    const predefinito = templatePredefinito(templates, tipoAzienda)
    setBozzaTemplateId(predefinito ? String(predefinito.id) : 'manuale')
    setBozzaOggetto(
      predefinito ? risolviTemplate(predefinito.subject, valoriTemplate) : ''
    )
    setBozzaCorpo(
      predefinito ? risolviTemplate(predefinito.htmlBody, valoriTemplate) : ''
    )
    setBozzaErrore(null)
    creaBozza.reset()
    inviaEmail.reset()
    setModoInvio(invio)
    setBozzaEditorKey((k) => k + 1)
    setBozzaAperta(true)
  }
  const titoloEmail = bloccatoContatto
    ? 'Contatto non contattabile'
    : motiviOffice365.length > 0
      ? motiviOffice365.map((m) => m.messaggio).join('; ')
      : undefined
  const aggiornaVersione = (version: number) => {
    qc.setQueryData<ContattoDettaglio>(['contatto', id], (corrente) =>
      corrente ? { ...corrente, version } : corrente
    )
  }
  const nomeCompleto = c
    ? [c.campi.nome, c.campi.cognome].filter(Boolean).join(' ').trim()
    : ''
  const rimuovi = useMutation({
    mutationFn: async (gdpr: boolean) =>
      gdpr
        ? api.post(`/contatti/${id}/cancella-gdpr`)
        : api.delete(`/contatti/${id}`),
    onSuccess: () => {
      toast.success(t('contacts.deleted'))
      qc.invalidateQueries({ queryKey: ['lista'] })
      qc.invalidateQueries({ queryKey: ['azienda'] })
      navigate({ to: '/companies/$id', params: { id: String(c!.azienda.id) } })
    },
  })
  const escludiEmail = useMutation({
    mutationFn: async () => {
      if (!c) throw new Error('Contatto non caricato')
      return (
        await api.post<ContattoDettaglio>(`/contatti/${id}/email-escludi`, {
          version: c.version,
        })
      ).data
    },
    onSuccess: (dettaglio) => {
      qc.setQueryData(['contatto', id], dettaglio)
      setEmailDaEscludere(false)
      toast.success('Email esclusa dalle proposte future')
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  // Rende principale questo contatto: il server toglie il flag al principale precedente della stessa azienda.
  const rendiPrincipale = useMutation({
    mutationFn: async () =>
      (await api.post<ContattoDettaglio>(`/contatti/${id}/principale`)).data,
    onSuccess: (dettaglio) => {
      qc.setQueryData(['contatto', id], dettaglio)
      qc.invalidateQueries({ queryKey: ['azienda'] })
      qc.invalidateQueries({ queryKey: ['lista'] })
      toast.success(t('contacts.madePrimary'))
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  useTitoloPagina(nomeCompleto ? `Contatto ${nomeCompleto}` : undefined)
  if (error) return <Errore messaggio={errorMessage(error)} />
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        {isLoading || !c ? (
          <Skeleton className='h-40 w-full' />
        ) : (
          <>
            <BannerContattabilita esito={contattabilita.data} />
            {c.campi.cancellazioneGdprIl ? (
              <Alert variant='destructive'>
                <AlertTriangle />
                <AlertTitle>{t('contacts.gdprBanner')}</AlertTitle>
                <AlertDescription>
                  {t('contacts.gdprBannerData', {
                    data: formatDataOra(c.campi.cancellazioneGdprIl),
                  })}
                </AlertDescription>
              </Alert>
            ) : null}
            <div className={testataScheda}>
              <div className={titoloScheda}>
                <p className='text-sm text-muted-foreground'>
                  <Link to='/contacts' className='hover:underline'>
                    {t('nav.contacts')}
                  </Link>{' '}
                  / {c.crmKey}
                </p>
                <h1 className='flex items-center gap-2 text-[1.85rem] leading-[1.08] font-semibold tracking-[-0.035em] text-balance'>
                  <UserRound
                    className='size-6 text-muted-foreground'
                    aria-hidden
                  />
                  {nomeCompleto}
                  {c.campi.principale === true && (
                    <Badge variant='secondary'>{t('common.primary')}</Badge>
                  )}
                  {c.campi.attivo === false && (
                    <Badge variant='outline'>{t('common.inactive')}</Badge>
                  )}
                </h1>
                <p className='flex flex-wrap items-center gap-2 text-muted-foreground'>
                  {c.campi.ruolo && <span>{String(c.campi.ruolo)} ·</span>}
                  <Link
                    to='/companies/$id'
                    params={{ id: String(c.azienda.id) }}
                    className='text-primary hover:underline'
                  >
                    {c.azienda.ragioneSociale}
                  </Link>
                  <QualificaBadge nome={c.azienda.qualifica} />
                </p>
              </div>
              <div className={barraScheda}>
                <AzioniArricchimento
                  entita='Contatto'
                  selezione={{ ids: [id] }}
                  n={1}
                  singolo
                />
                <AzioniRecordButtons tipo='contatto' id={id} />
                {c.campi.principale !== true && (
                  <ActionTooltip label={t('common.makePrimary')}>
                    <Button
                      variant='outline'
                      size='icon'
                      onClick={() => rendiPrincipale.mutate()}
                      aria-label={t('common.makePrimary')}
                      disabled={rendiPrincipale.isPending}
                    >
                      <Star />
                    </Button>
                  </ActionTooltip>
                )}
                {c.campi.email && (
                  <ActionTooltip
                    label={
                      bloccatoContatto
                        ? 'Non contattare: vedi il motivo sopra'
                        : t('contacts.write')
                    }
                  >
                    <Button variant='outline' size='icon' asChild>
                      <a
                        href={
                          bloccatoContatto
                            ? undefined
                            : `mailto:${c.campi.email}`
                        }
                        aria-label={t('contacts.write')}
                        aria-disabled={bloccatoContatto || undefined}
                        className={
                          bloccatoContatto
                            ? 'pointer-events-none opacity-50'
                            : undefined
                        }
                      >
                        <Mail />
                      </a>
                    </Button>
                  </ActionTooltip>
                )}
                {c.campi.email && (
                  <ActionTooltip label={t('email.copy')}>
                    <CopiaEmail
                      email={String(c.campi.email)}
                      className='border border-input bg-background hover:bg-accent'
                    />
                  </ActionTooltip>
                )}
                {c.campi.email && (
                  <ActionTooltip label='Escludi email dalle proposte future'>
                    <Button
                      variant='outline'
                      size='icon'
                      onClick={() => setEmailDaEscludere(true)}
                      aria-label='Escludi email dalle proposte future'
                      disabled={escludiEmail.isPending}
                    >
                      <MailX />
                    </Button>
                  </ActionTooltip>
                )}
                {/* Bozza Outlook e, se l'Admin lo consente, invio diretto: due pulsanti distinti */}
                {c.campi.email && (
                  <ActionTooltip
                    label={
                      bloccatoContatto
                        ? 'Non contattare: clicca per vedere il motivo'
                        : motiviOffice365.length > 0
                          ? 'Bozza Outlook non disponibile: clicca per vedere il motivo'
                          : 'Crea bozza Outlook'
                    }
                  >
                    <Button
                      variant='outline'
                      size='icon'
                      onClick={() => apriEmail(false)}
                      aria-label={'Crea bozza Outlook'}
                      title={titoloEmail}
                    >
                      <PenLine className='size-4' />
                    </Button>
                  </ActionTooltip>
                )}
                {c.campi.email && invioDiretto && (
                  <ActionTooltip
                    label={
                      bloccatoContatto
                        ? 'Non contattare: clicca per vedere il motivo'
                        : motiviOffice365.length > 0
                          ? 'Invio Outlook non disponibile: clicca per vedere il motivo'
                          : 'Invia email da Outlook'
                    }
                  >
                    <Button
                      variant='outline'
                      size='icon'
                      onClick={() => apriEmail(true)}
                      aria-label={'Invia email da Outlook'}
                      title={titoloEmail}
                    >
                      <Send className='size-4' />
                    </Button>
                  </ActionTooltip>
                )}
                {nomeCompleto && (
                  <ActionTooltip label={t('common.searchGoogle')}>
                    <Button variant='outline' size='icon' asChild>
                      <a
                        href={`https://www.google.com/search?q=${encodeURIComponent(nomeCompleto)}`}
                        target='_blank'
                        rel='noopener noreferrer'
                        aria-label={t('common.searchGoogle')}
                      >
                        <Search />
                      </a>
                    </Button>
                  </ActionTooltip>
                )}
                {nomeCompleto && (
                  <ActionTooltip label={t('contacts.searchLinkedIn')}>
                    <Button variant='outline' size='icon' asChild>
                      <a
                        href={`https://www.linkedin.com/search/results/people/?keywords=${encodeURIComponent(nomeCompleto)}`}
                        target='_blank'
                        rel='noopener noreferrer'
                        aria-label={t('contacts.searchLinkedIn')}
                      >
                        <LinkedInIcon />
                      </a>
                    </Button>
                  </ActionTooltip>
                )}
                <AggiungiListaEsclusione
                  tipo='contatti'
                  id={id}
                  soloIcona
                  disabilitato={!c.campi.email}
                  motivoDisabilitato="Il contatto non ha un'email"
                />
                <Button
                  variant='outline'
                  onClick={() => setElimina('normale')}
                  aria-label={t('contacts.delete')}
                >
                  <Trash2 />
                </Button>
              </div>
            </div>

            <ArricchimentiInCorso entita='Contatto' id={id} />
            <ProposteRiquadro entita='Contatto' id={id} />

            <Tabs defaultValue='dati'>
              <TabsList className='h-auto flex-wrap'>
                <TabsTrigger value='dati'>{t('common.data')}</TabsTrigger>
                <TabsTrigger value='verifiche'>
                  {t('contacts.verifications')}
                </TabsTrigger>
                {relazioniTab.map((group) => (
                  <TabsTrigger key={group.key} value={group.key}>
                    {group.label}
                  </TabsTrigger>
                ))}
                <TabsTrigger value='storico'>{t('common.history')}</TabsTrigger>
              </TabsList>
              <TabsContent value='dati' className='grid gap-4'>
                <PannelloScheda
                  titolo={t('contacts.dataTitle')}
                  azioni={
                    !modifica && (
                      <ActionTooltip label={t('common.edit')}>
                        <Button
                          variant='outline'
                          size='icon'
                          onClick={() => setModifica(true)}
                          aria-label={t('common.edit')}
                        >
                          <Pencil />
                        </Button>
                      </ActionTooltip>
                    )
                  }
                >
                  {modifica && sezioniDisposte ? (
                    <CampiForm
                      idPrefix='contatto'
                      sezioni={sezioniDisposte}
                      valori={valori}
                      azioniInAlto
                      onCancel={() => setModifica(false)}
                      onSubmit={async (campi) => {
                        try {
                          const { data } = await api.put<ContattoDettaglio>(
                            `/contatti/${id}`,
                            { version: c.version, campi }
                          )
                          qc.setQueryData(['contatto', id], data)
                          qc.invalidateQueries({
                            queryKey: ['campi-calcolati', 'Contatto', id],
                          })
                          qc.invalidateQueries({ queryKey: ['storico'] })
                          qc.invalidateQueries({ queryKey: ['lista'] })
                          toast.success(t('contacts.updated'))
                          setModifica(false)
                        } catch (e) {
                          if (Object.keys(fieldErrors(e)).length === 0)
                            toast.error(errorMessage(e))
                          throw e
                        }
                      }}
                    >
                      <RelazioniCard
                        tipo='contatto'
                        oggettoId={null}
                        id={id}
                        version={c.version}
                        mode='edit'
                        onVersionChange={aggiornaVersione}
                      />
                    </CampiForm>
                  ) : (
                    sezioniDisposte && (
                      <>
                        <Riepilogo sezioni={sezioniDisposte} valori={valori} />
                        <RelazioniCard
                          tipo='contatto'
                          oggettoId={null}
                          id={id}
                          mode='read'
                        />
                      </>
                    )
                  )}
                </PannelloScheda>
                {relazioniScheda.map((group) => (
                  <div key={group.key} className='grid gap-4'>
                    {group.sorgenteNome === 'attivita' && (
                      <div className='flex justify-end'>
                        <NuovoRecordButton
                          name='attivita'
                          label={t('activities.new')}
                          precompilate={{ contatto: id }}
                        />
                      </div>
                    )}
                    <RelazioniGriglia
                      targetTipo='contatto'
                      targetOggettoId={null}
                      targetId={id}
                      group={group}
                    />
                  </div>
                ))}
                <BloccoOdooPersona id={id} email={valori.email} />
                <PannelloScheda titolo={t('common.record')}>
                  <CampiScheda>
                    <CampoScheda etichetta={t('common.crmKey')} mono>
                      {c.crmKey}
                    </CampoScheda>
                    <AuditBox audit={c.audit} />
                  </CampiScheda>
                  {me?.isAdmin && (
                    <Button
                      variant='link'
                      className='mt-4 h-auto justify-start p-0 text-destructive'
                      onClick={() => setElimina('gdpr')}
                    >
                      {t('contacts.gdpr')}
                    </Button>
                  )}
                </PannelloScheda>
              </TabsContent>
              {relazioniTab.map((group) => (
                <TabsContent
                  key={group.key}
                  value={group.key}
                  className='grid gap-4'
                >
                  {group.sorgenteNome === 'attivita' && (
                    <div className='flex justify-end'>
                      <NuovoRecordButton
                        name='attivita'
                        label={t('activities.new')}
                        precompilate={{ contatto: id }}
                      />
                    </div>
                  )}
                  <RelazioniGriglia
                    targetTipo='contatto'
                    targetOggettoId={null}
                    targetId={id}
                    group={group}
                  />
                </TabsContent>
              ))}
              <TabsContent
                value='verifiche'
                className='grid gap-4 md:grid-cols-2'
              >
                <PannelloScheda titolo={t('common.email')}>
                  <CampiScheda colonne={2}>
                    <CampoScheda etichetta={t('common.email')}>
                      <div className='grid gap-1'>
                        <span className='inline-flex items-center gap-1'>
                          <span>{c.campi.email ?? '—'}</span>
                          <CopiaEmail
                            email={
                              c.campi.email == null
                                ? null
                                : String(c.campi.email)
                            }
                          />
                        </span>
                        {c.emailEscluse.length > 0 && (
                          <span className='text-xs text-muted-foreground'>
                            Escluse: {c.emailEscluse.join(', ')}
                          </span>
                        )}
                      </div>
                    </CampoScheda>
                    <CampoScheda etichetta={t('contacts.emailResult')}>
                      {c.campi.esitoVerificaEmail ?? '—'}
                    </CampoScheda>
                    <CampoScheda etichetta={t('contacts.confidence')}>
                      {c.campi.confidenzaEmail ?? '—'}
                    </CampoScheda>
                    <CampoScheda etichetta={t('contacts.verifiedOn')}>
                      {formatDataOra(c.campi.emailVerificataIl) || '—'}
                    </CampoScheda>
                  </CampiScheda>
                </PannelloScheda>
                <PannelloScheda titolo={t('contacts.linkedinEmployment')}>
                  <CampiScheda colonne={2}>
                    <CampoScheda etichetta={t('contacts.profile')}>
                      {c.campi.linkedIn ? (
                        <a
                          href={String(c.campi.linkedIn)}
                          target='_blank'
                          rel='noreferrer noopener'
                          className='text-primary hover:underline'
                        >
                          {String(c.campi.linkedIn).replace(
                            /^https?:\/\/(www\.)?/,
                            ''
                          )}
                        </a>
                      ) : (
                        t('contacts.notLinked')
                      )}
                    </CampoScheda>
                    <CampoScheda etichetta={t('contacts.attachedOn')}>
                      {formatDataOra(c.campi.linkedInAgganciatoIl) || '—'}
                    </CampoScheda>
                    <CampoScheda etichetta={t('contacts.headline')}>
                      {c.campi.linkedInHeadline ?? '—'}
                    </CampoScheda>
                    <CampoScheda etichetta={t('contacts.location')}>
                      {c.campi.linkedInLocalita ?? '—'}
                    </CampoScheda>
                    <CampoScheda etichetta={t('contacts.employmentStatus')}>
                      {String(c.campi.statoImpiego)}
                    </CampoScheda>
                    <CampoScheda etichetta={t('contacts.declaredCompany')}>
                      {c.campi.aziendaAttualeDichiarata ?? '—'}
                    </CampoScheda>
                    <CampoScheda etichetta={t('contacts.verifiedOn')}>
                      {formatDataOra(c.campi.impiegoVerificatoIl) || '—'}
                    </CampoScheda>
                  </CampiScheda>
                </PannelloScheda>
                {c.esperienze.length > 0 && (
                  <PannelloScheda
                    titolo={t('contacts.experiences')}
                    className='md:col-span-2'
                  >
                    <ol className='grid gap-3'>
                      {c.esperienze.map((e, i) => (
                        <li key={i} className='grid gap-0.5 border-s-2 ps-3'>
                          <span className='font-medium'>
                            {e.ruolo ?? t('contacts.roleNotIndicated')} ·{' '}
                            {e.azienda}
                            {e.attuale && (
                              <Badge variant='secondary' className='ms-2'>
                                {t('contacts.current')}
                              </Badge>
                            )}
                          </span>
                          <span className='text-sm text-muted-foreground'>
                            {[
                              e.inizio,
                              e.attuale ? t('contacts.today') : e.fine,
                            ]
                              .filter(Boolean)
                              .join(' – ')}
                          </span>
                        </li>
                      ))}
                    </ol>
                  </PannelloScheda>
                )}
              </TabsContent>
              <TabsContent value='storico'>
                <Storico url={`/contatti/${id}/storico`} />
              </TabsContent>
            </Tabs>
            <ConfirmDialog
              open={emailDaEscludere}
              onOpenChange={(o) => !o && setEmailDaEscludere(false)}
              title='Escludi email'
              desc='L’email verrà tolta dal contatto e non verrà più proposta dagli arricchimenti email. L’indirizzo resterà nell’elenco delle email escluse.'
              confirmText='Escludi email'
              destructive
              handleConfirm={() => escludiEmail.mutate()}
            />
            <ConfirmDialog
              open={elimina !== null}
              onOpenChange={(o) => !o && setElimina(null)}
              title={
                elimina === 'gdpr'
                  ? t('contacts.gdprTitle')
                  : t('contacts.delete')
              }
              desc={
                elimina === 'gdpr'
                  ? t('contacts.gdprDescription')
                  : t('contacts.confirmDelete')
              }
              confirmText={t('common.delete')}
              destructive
              handleConfirm={() => {
                rimuovi.mutate(elimina === 'gdpr')
                setElimina(null)
              }}
            />

            {/* Bozza Outlook o invio diretto, secondo il pulsante usato */}
            <Dialog open={bozzaAperta} onOpenChange={setBozzaAperta}>
              <DialogContent className='flex max-h-[96vh] w-[98vw] max-w-none flex-col overflow-hidden sm:max-w-[98vw]'>
                <DialogHeader>
                  <DialogTitle>
                    {modoInvio
                      ? 'Invia email da Outlook'
                      : 'Crea bozza Outlook'}
                  </DialogTitle>
                  <DialogDescription>
                    Nuova email per {c.campi.email}
                    {nomeCompleto ? ` — ${nomeCompleto}` : ''}
                  </DialogDescription>
                  {tipoAzienda && (
                    <p className='text-sm text-muted-foreground'>
                      Tipo azienda:{' '}
                      <span className='font-medium text-foreground'>
                        {etichetteTipoAzienda[tipoAzienda]}
                      </span>
                    </p>
                  )}
                </DialogHeader>
                {(bloccatoContatto || motiviOffice365.length > 0) && (
                  <Alert variant='destructive'>
                    <AlertTriangle />
                    <AlertDescription className='grid gap-2'>
                      <p className='font-medium'>
                        {bloccatoContatto
                          ? 'Il contatto non è contattabile (vedi il motivo nella scheda).'
                          : modoInvio
                            ? 'L’invio da Outlook non è disponibile:'
                            : 'La bozza Outlook non è disponibile:'}
                      </p>
                      <ul className='grid gap-2'>
                        {motiviOffice365.map((m) => (
                          <li key={m.codice}>
                            {m.messaggio}
                            <code className='mt-0.5 block rounded bg-muted px-2 py-1 text-xs [overflow-wrap:anywhere]'>
                              [{m.codice}] {m.dettagli}
                            </code>
                          </li>
                        ))}
                      </ul>
                      {!office365Collegato && (
                        <Link
                          to='/impostazioni-utente/office365'
                          className='underline underline-offset-4'
                        >
                          Vai a Impostazioni › Office 365
                        </Link>
                      )}
                      <span className='text-xs'>
                        Il dettaglio completo è nei Log di sistema (Setup › Log
                        di sistema, categoria Office365).
                      </span>
                    </AlertDescription>
                  </Alert>
                )}
                {bozzaErrore && (
                  <Alert variant='destructive'>
                    <AlertTriangle />
                    <AlertDescription className='[overflow-wrap:anywhere]'>
                      {modoInvio
                        ? 'Invio non riuscito'
                        : 'Creazione bozza non riuscita'}
                      : {bozzaErrore}
                    </AlertDescription>
                  </Alert>
                )}
                <div className='grid min-h-0 flex-1 gap-4 overflow-y-auto py-3 pr-1 lg:grid-cols-2 lg:overflow-hidden'>
                  <div className='grid content-start gap-3 lg:overflow-y-auto lg:pr-2'>
                    <div className='grid gap-1.5'>
                      <Label htmlFor='bozza-template'>Template email</Label>
                      <Select
                        value={bozzaTemplateId}
                        onValueChange={(value) => {
                          setBozzaTemplateId(value)
                          const selected = templates.find(
                            (template) => String(template.id) === value
                          )
                          if (selected) {
                            setBozzaOggetto(
                              risolviTemplate(selected.subject, valoriTemplate)
                            )
                            setBozzaCorpo(
                              risolviTemplate(selected.htmlBody, valoriTemplate)
                            )
                            // Il corpo è un editor non controllato: la chiave lo rimonta con il nuovo contenuto.
                            setBozzaEditorKey((k) => k + 1)
                          }
                        }}
                      >
                        <SelectTrigger id='bozza-template'>
                          <SelectValue />
                        </SelectTrigger>
                        <SelectContent>
                          <SelectItem value='manuale'>
                            Scrittura manuale
                          </SelectItem>
                          {templates
                            .filter((template) => template.attivo)
                            .map((template) => (
                              <SelectItem
                                key={template.id}
                                value={String(template.id)}
                              >
                                {template.name}
                              </SelectItem>
                            ))}
                        </SelectContent>
                      </Select>
                    </div>
                    <div className='grid gap-1.5'>
                      <Label htmlFor='bozza-a'>A</Label>
                      <Input
                        id='bozza-a'
                        value={String(c.campi.email ?? '')}
                        readOnly
                        className='bg-muted'
                      />
                    </div>
                    <div className='grid gap-1.5'>
                      <Label htmlFor='bozza-oggetto'>Oggetto</Label>
                      <Input
                        id='bozza-oggetto'
                        placeholder={`Riferimento: ${c.crmKey}`}
                        value={bozzaOggetto}
                        onChange={(e) => setBozzaOggetto(e.target.value)}
                      />
                    </div>
                    <div className='grid gap-1.5'>
                      <Label htmlFor='bozza-body'>Corpo</Label>
                      <EditorHtmlVisuale
                        key={bozzaEditorKey}
                        id='bozza-body'
                        value={bozzaCorpo}
                        onChange={setBozzaCorpo}
                        minHeightClass='min-h-[30vh]'
                      />
                    </div>
                  </div>
                  <div className='flex min-h-0 flex-col rounded-md border bg-muted/30 p-3'>
                    <p className='mb-2 text-xs font-medium tracking-wide text-muted-foreground uppercase'>
                      Anteprima{firmaBozza ? ' (con firma)' : ''}
                    </p>
                    <p className='mb-2 text-sm font-medium'>
                      {bozzaOggetto || '(nessun oggetto)'}
                    </p>
                    <iframe
                      title='Anteprima corpo email'
                      sandbox=''
                      srcDoc={anteprimaBozza}
                      className='h-[40vh] min-h-0 w-full flex-1 rounded border bg-white lg:h-auto'
                    />
                  </div>
                </div>
                <DialogFooter>
                  <Button
                    variant='outline'
                    onClick={() => setBozzaAperta(false)}
                  >
                    Annulla
                  </Button>
                  {modoInvio ? (
                    <Button
                      disabled={
                        inviaEmail.isPending ||
                        bloccatoContatto ||
                        motiviOffice365.length > 0 ||
                        !bozzaOggetto.trim()
                      }
                      onClick={() => setConfermaInvio(true)}
                    >
                      <Send />
                      {inviaEmail.isPending ? 'Invio…' : 'Invia email'}
                    </Button>
                  ) : (
                    <Button
                      disabled={
                        creaBozza.isPending ||
                        bloccatoContatto ||
                        motiviOffice365.length > 0
                      }
                      onClick={() =>
                        creaBozza.mutate({
                          a: String(c.campi.email ?? ''),
                          oggetto: bozzaOggetto,
                          body: bozzaCorpo,
                          templateId:
                            bozzaTemplateId === 'manuale'
                              ? undefined
                              : Number(bozzaTemplateId),
                        })
                      }
                    >
                      {creaBozza.isPending
                        ? 'Creazione…'
                        : 'Crea bozza Outlook'}
                    </Button>
                  )}
                </DialogFooter>
              </DialogContent>
            </Dialog>
            <ConfirmDialog
              open={confermaInvio}
              onOpenChange={(o) => !o && setConfermaInvio(false)}
              title='Inviare l’email adesso?'
              desc={`L’email «${bozzaOggetto}» parte subito dalla tua casella Outlook verso ${String(c.campi.email ?? '')}, con la tua firma. Non si potrà annullare.`}
              confirmText='Invia'
              isLoading={inviaEmail.isPending}
              handleConfirm={() =>
                inviaEmail.mutate({
                  a: String(c.campi.email ?? ''),
                  oggetto: bozzaOggetto,
                  body: bozzaCorpo,
                  templateId:
                    bozzaTemplateId === 'manuale'
                      ? undefined
                      : Number(bozzaTemplateId),
                })
              }
            />
          </>
        )}
      </Main>
    </>
  )
}

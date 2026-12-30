import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  Building2,
  ExternalLink,
  Pencil,
  Search,
  Share2,
  Trash2,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe } from '@/stores/auth-store'
import {
  api,
  errorMessage,
  fieldErrors,
  type AziendaDettaglio,
} from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { urlCercaGoogleAzienda } from '@/lib/nome-ricerca'
import { useTitoloPagina } from '@/hooks/use-titolo-pagina'
import { Button } from '@/components/ui/button'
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
import { ContattiAzienda } from '@/features/aziende/contatti-azienda'
import { AzioniRecordButtons } from '@/features/azioni/action-buttons'
import {
  AggiungiListaEsclusione,
  BannerContattabilita,
  BannerContattiEsclusi,
  useContattabilita,
  useContattiNonContattabili,
} from '@/features/blacklist/blacklist'
import { CondividiDialog } from '@/features/condivisione/condividi-dialog'
import { NuovoContattoDialog } from '@/features/contatti/nuovo'
import {
  aggiungiCampiCalcolati,
  useCampiCalcolati,
  valoriCalcolatiDa,
} from '@/features/entita/campi-calcolati'
import { CampiForm, valoriDa } from '@/features/entita/campi-form'
import { useQualifiche } from '@/features/entita/catalogo'
import { useSezioniAzienda } from '@/features/entita/definizioni'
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
import { BloccoOdoo } from '@/features/odoo/blocco-azienda'
import { useRelazioniInEntrata } from '@/features/oggetti/api'
import { NuovoRecordButton } from '@/features/oggetti/pagine'
import { RelazioniCard, RelazioniGriglia } from '@/features/oggetti/relazioni'

export function AziendaPage({ id }: { id: number }) {
  const contattabilitaAzienda = useContattabilita('aziende', id)
  const contattiEsclusi = useContattiNonContattabili(id)
  const qc = useQueryClient()
  const me = useMe()
  const { t } = useI18n()
  const navigate = useNavigate()
  const sezioni = useSezioniAzienda()
  const { groups: relazioniInEntrata } = useRelazioniInEntrata('azienda', null)
  const { data: calcolati } = useCampiCalcolati('Azienda', id)
  const righeCalcolate = calcolati?.righe
  const sezioniConCalcolati = useMemo(
    () => aggiungiCampiCalcolati(sezioni, righeCalcolate),
    [sezioni, righeCalcolate]
  )
  const { data: layoutAzienda } = useLayoutUtente('azienda')
  const { tab: relazioniTab, scheda: relazioniScheda } = useMemo(
    () => disponiRelazioni(relazioniInEntrata, layoutAzienda),
    [relazioniInEntrata, layoutAzienda]
  )
  const sezioniDisposte = useMemo(
    () =>
      sezioniConCalcolati &&
      disponiSezioni(
        sezioniConCalcolati,
        layoutAzienda,
        t('objectManager.layoutAltriCampi')
      ),
    [sezioniConCalcolati, layoutAzienda, t]
  )
  const { data: qualifiche = [] } = useQualifiche()
  const [modifica, setModifica] = useState(false)
  const [elimina, setElimina] = useState(false)
  const [condividi, setCondividi] = useState(false)
  const [nuovoContatto, setNuovoContatto] = useState(false)
  const {
    data: a,
    isLoading,
    error,
  } = useQuery({
    queryKey: ['azienda', id],
    queryFn: async () =>
      (await api.get<AziendaDettaglio>(`/aziende/${id}`)).data,
  })
  const valori = useMemo(
    () =>
      a
        ? {
            ...valoriDa(
              a.campi,
              a.customFields,
              Object.fromEntries(
                a.chiavi.map((k) => [`chiave.${k.codice}`, k.valore])
              )
            ),
            ...valoriCalcolatiDa(righeCalcolate),
          }
        : {},
    [a, righeCalcolate]
  )
  const aggiorna = (d: AziendaDettaglio) => {
    qc.setQueryData(['azienda', id], d)
    qc.invalidateQueries({ queryKey: ['campi-calcolati', 'Azienda', id] })
    qc.invalidateQueries({ queryKey: ['storico'] })
    qc.invalidateQueries({ queryKey: ['lista'] })
  }
  const aggiornaVersione = (version: number) => {
    qc.setQueryData<AziendaDettaglio>(['azienda', id], (corrente) =>
      corrente ? { ...corrente, version } : corrente
    )
  }
  const salva = async (campi: Record<string, string | null>) => {
    try {
      const { data } = await api.put<AziendaDettaglio>(`/aziende/${id}`, {
        version: a!.version,
        campi,
      })
      aggiorna(data)
      toast.success(t('companies.updated'))
      setModifica(false)
    } catch (e) {
      if (Object.keys(fieldErrors(e)).length === 0) toast.error(errorMessage(e))
      throw e
    }
  }
  const cambiaQualifica = useMutation({
    mutationFn: async (q: string) =>
      (
        await api.put<AziendaDettaglio>(`/aziende/${id}`, {
          version: a!.version,
          campi: { qualifica: q },
        })
      ).data,
    onSuccess: (d) => {
      aggiorna(d)
      toast.success(
        t('companies.qualificationChanged', {
          value: String(d.campi.qualifica),
        })
      )
    },
  })
  const rimuovi = useMutation({
    mutationFn: async () => api.delete(`/aziende/${id}`),
    onSuccess: () => {
      toast.success(t('companies.deleted'))
      qc.invalidateQueries({ queryKey: ['lista'] })
      navigate({ to: '/companies' })
    },
  })
  const principale = useMutation({
    mutationFn: async (cid: number) => api.post(`/contatti/${cid}/principale`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['azienda', id] })
      qc.invalidateQueries({ queryKey: ['lista'] })
    },
  })
  const [contattoDaEliminare, setContattoDaEliminare] = useState<{
    id: number
    nome: string
  } | null>(null)
  const eliminaContatto = useMutation({
    mutationFn: async (cid: number) => api.delete(`/contatti/${cid}`),
    onSuccess: () => {
      toast.success(t('contacts.deleted'))
      qc.invalidateQueries({ queryKey: ['azienda', id] })
      qc.invalidateQueries({ queryKey: ['storico'] })
      qc.invalidateQueries({ queryKey: ['lista'] })
    },
    onError: (e) => {
      const msg = errorMessage(e)
      if (msg) toast.error(msg)
    },
  })

  useTitoloPagina(a ? `Azienda ${String(a.campi.ragioneSociale)}` : undefined)
  if (error) return <Errore messaggio={errorMessage(error)} />
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        {isLoading || !a ? (
          <Skeleton className='h-40 w-full' />
        ) : (
          <>
            <BannerContattabilita esito={contattabilitaAzienda.data} />
            {/* Se è esclusa l'intera azienda il banner qui sopra basta: i contatti lo sono di conseguenza. */}
            {contattabilitaAzienda.data?.contattabile !== false && (
              <BannerContattiEsclusi dati={contattiEsclusi.data} />
            )}
            <div className={testataScheda}>
              <div className={titoloScheda}>
                <p className='text-sm text-muted-foreground'>
                  <Link to='/companies' className='hover:underline'>
                    {t('nav.companies')}
                  </Link>{' '}
                  / {a.crmKey}
                </p>
                <h1 className='flex items-center gap-2 text-[1.85rem] leading-[1.08] font-semibold tracking-[-0.035em] text-balance'>
                  <Building2
                    className='size-6 text-muted-foreground'
                    aria-hidden
                  />
                  {String(a.campi.ragioneSociale)}
                </h1>
                <p className='text-muted-foreground'>
                  {[
                    [
                      a.campi.citta,
                      a.campi.provincia && `(${a.campi.provincia})`,
                    ]
                      .filter(Boolean)
                      .join(' '),
                    a.campi.partitaIva &&
                      t('companies.vat', { value: String(a.campi.partitaIva) }),
                    a.campi.fatturato &&
                      t('companies.revenue', {
                        value: formatNumero(a.campi.fatturato),
                      }),
                  ]
                    .filter(Boolean)
                    .join(' · ')}
                </p>
              </div>
              <div className={barraScheda}>
                <label className='sr-only' htmlFor='qualifica-rapida'>
                  {t('companies.qualification')}
                </label>
                <Select
                  value={String(a.campi.qualifica)}
                  onValueChange={(q) => cambiaQualifica.mutate(q)}
                  disabled={cambiaQualifica.isPending}
                >
                  <SelectTrigger
                    id='qualifica-rapida'
                    className='w-44'
                    aria-label={t('companies.qualification')}
                  >
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    {qualifiche
                      .filter((q) => q.attiva || q.nome === a.campi.qualifica)
                      .map((q) => (
                        <SelectItem key={q.id} value={q.nome}>
                          <QualificaBadge nome={q.nome} />
                        </SelectItem>
                      ))}
                  </SelectContent>
                </Select>
                <AzioniArricchimento
                  entita='Azienda'
                  selezione={{ ids: [id] }}
                  n={1}
                  singolo
                />
                <AzioniRecordButtons tipo='azienda' id={id} />
                {a.campi.ragioneSociale && (
                  <ActionTooltip label={t('common.searchGoogle')}>
                    <Button variant='outline' size='icon' asChild>
                      <a
                        href={urlCercaGoogleAzienda(
                          String(a.campi.ragioneSociale),
                          a.campi.citta ? String(a.campi.citta) : null
                        )}
                        target='_blank'
                        rel='noopener noreferrer'
                        aria-label={t('common.searchGoogle')}
                      >
                        <Search />
                      </a>
                    </Button>
                  </ActionTooltip>
                )}
                {a.campi.ragioneSociale && (
                  <ActionTooltip label={t('companies.searchLinkedIn')}>
                    <Button variant='outline' size='icon' asChild>
                      <a
                        href={`https://www.linkedin.com/search/results/companies/?keywords=${encodeURIComponent(String(a.campi.ragioneSociale))}`}
                        target='_blank'
                        rel='noopener noreferrer'
                        aria-label={t('companies.searchLinkedIn')}
                      >
                        <LinkedInIcon />
                      </a>
                    </Button>
                  </ActionTooltip>
                )}
                {a.campi.sito && (
                  <ActionTooltip label={t('common.website')}>
                    <Button variant='outline' size='icon' asChild>
                      <a
                        href={
                          /^https?:/.test(String(a.campi.sito))
                            ? String(a.campi.sito)
                            : `https://${a.campi.sito}`
                        }
                        target='_blank'
                        rel='noreferrer noopener'
                        aria-label={t('common.website')}
                      >
                        <ExternalLink />
                      </a>
                    </Button>
                  </ActionTooltip>
                )}
                <ActionTooltip label={t('sharing.share')}>
                  <Button
                    variant='outline'
                    size='icon'
                    onClick={() => setCondividi(true)}
                    aria-label={t('sharing.share')}
                  >
                    <Share2 />
                  </Button>
                </ActionTooltip>
                <CondividiDialog
                  open={condividi}
                  onOpenChange={setCondividi}
                  entita='azienda'
                  base={`/aziende/${id}`}
                  id={id}
                />
                <AggiungiListaEsclusione
                  tipo='aziende'
                  id={id}
                  soloIcona
                  disabilitato={!a.campi.partitaIva}
                  motivoDisabilitato="Serve la Partita IVA per bloccare l'Azienda"
                />
                {me?.isAdmin && (
                  <Button
                    variant='outline'
                    size='icon'
                    onClick={() => setElimina(true)}
                    aria-label={t('companies.delete')}
                  >
                    <Trash2 />
                  </Button>
                )}
              </div>
            </div>

            <ArricchimentiInCorso entita='Azienda' id={id} />
            <ProposteRiquadro entita='Azienda' id={id} />

            <Tabs defaultValue='dati'>
              <TabsList className='h-auto flex-wrap'>
                <TabsTrigger value='dati'>{t('common.data')}</TabsTrigger>
                <TabsTrigger value='contatti'>
                  {t('common.contacts')} ({a.contatti.length})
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
                  titolo={t('companies.dataTitle')}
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
                      idPrefix='azienda'
                      sezioni={sezioniDisposte}
                      valori={valori}
                      onSubmit={salva}
                      onCancel={() => setModifica(false)}
                      azioniInAlto
                    >
                      <RelazioniCard
                        tipo='azienda'
                        oggettoId={null}
                        id={id}
                        version={a.version}
                        mode='edit'
                        onVersionChange={aggiornaVersione}
                      />
                    </CampiForm>
                  ) : (
                    sezioniDisposte && (
                      <>
                        <Riepilogo sezioni={sezioniDisposte} valori={valori} />
                        <RelazioniCard
                          tipo='azienda'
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
                          precompilate={{ azienda: id }}
                        />
                      </div>
                    )}
                    <RelazioniGriglia
                      targetTipo='azienda'
                      targetOggettoId={null}
                      targetId={id}
                      group={group}
                    />
                  </div>
                ))}
                <BloccoOdoo id={id} partitaIva={valori.partitaIva} />
                <PannelloScheda titolo={t('common.record')}>
                  <CampiScheda>
                    <CampoScheda etichetta={t('common.crmKey')} mono>
                      {a.crmKey}
                    </CampoScheda>
                    <AuditBox audit={a.audit} />
                  </CampiScheda>
                </PannelloScheda>
              </TabsContent>
              <TabsContent value='contatti'>
                <ContattiAzienda
                  crmKey={a.crmKey}
                  onNuovo={() => setNuovoContatto(true)}
                  onPrincipale={(cid) => principale.mutate(cid)}
                  onElimina={setContattoDaEliminare}
                />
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
                        precompilate={{ azienda: id }}
                      />
                    </div>
                  )}
                  <RelazioniGriglia
                    targetTipo='azienda'
                    targetOggettoId={null}
                    targetId={id}
                    group={group}
                  />
                </TabsContent>
              ))}
              <TabsContent value='storico'>
                <Storico url={`/aziende/${id}/storico`} />
              </TabsContent>
            </Tabs>
            <NuovoContattoDialog
              aziendaId={id}
              open={nuovoContatto}
              onOpenChange={setNuovoContatto}
            />
            <ConfirmDialog
              open={contattoDaEliminare !== null}
              onOpenChange={(aperto) => !aperto && setContattoDaEliminare(null)}
              title={t('contacts.delete')}
              desc={t('common.confirmDeleteContact', {
                name: contattoDaEliminare?.nome || '',
              })}
              confirmText={t('common.delete')}
              destructive
              isLoading={eliminaContatto.isPending}
              handleConfirm={() => {
                const c = contattoDaEliminare
                if (!c) return
                eliminaContatto.mutate(c.id, {
                  onSettled: () => setContattoDaEliminare(null),
                })
              }}
            />
            <ConfirmDialog
              open={elimina}
              onOpenChange={setElimina}
              title={t('companies.delete')}
              desc={t('common.confirmDeleteCompany', {
                name: String(a.campi.ragioneSociale),
                count: a.contatti.length,
              })}
              confirmText={t('common.delete')}
              destructive
              handleConfirm={() => {
                rimuovi.mutate()
                setElimina(false)
              }}
            />
          </>
        )}
      </Main>
    </>
  )
}

export function Errore({ messaggio }: { messaggio: string }) {
  return (
    <>
      <PageHeader />
      <Main>
        <p role='alert' className='text-destructive'>
          {messaggio}
        </p>
      </Main>
    </>
  )
}

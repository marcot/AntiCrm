import { useEffect, useRef, useState } from 'react'
import { Link, useRouterState } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Maximize2, Plus, Send, Sparkles } from 'lucide-react'
import { toast } from 'sonner'
import { create } from 'zustand'
import { useMe } from '@/stores/auth-store'
import { errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from '@/components/ui/sheet'
import { Switch } from '@/components/ui/switch'
import { Textarea } from '@/components/ui/textarea'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/layout/page-header'
import {
  contestoDaPercorso,
  useAdminAssistente,
  useConversazione,
  useConversazioni,
  useCreaConversazione,
  useDecidiAzione,
  useImpostaAdminAssistente,
  useInviaMessaggio,
  useStatoAssistente,
  type AzioneAssistente,
  type DatiRicerca,
} from './api'
import { MarkdownAssistente } from './markdown'

/** Conversazione scelta, condivisa tra il pannello laterale e la pagina a pieno schermo. */
const useConversazioneScelta = create<{
  id: number | null
  scegli: (id: number | null) => void
}>((set) => ({ id: null, scegli: (id) => set({ id }) }))

/** Assistente AI globale: il pannello si apre dal pulsante in basso a destra su tutte le pagine autenticate. */
export function AssistenteAi() {
  const me = useMe()
  const { t } = useI18n()
  const [aperto, setAperto] = useState(false)
  const pathname = useRouterState({ select: (s) => s.location.pathname })
  // Nella pagina dedicata la chat è già a pieno schermo: il pulsante non serve.
  if (!me || pathname === '/assistente') return null
  return (
    <>
      <Button
        type='button'
        className='fixed right-4 bottom-4 z-40 rounded-full shadow-lg'
        onClick={() => setAperto(true)}
      >
        <Sparkles className='size-4' />
        {t('assistente.apri')}
      </Button>
      <Sheet open={aperto} onOpenChange={setAperto}>
        <SheetContent
          side='right'
          className='flex w-full flex-col gap-0 p-0 sm:max-w-xl'
        >
          <PannelloAssistente
            admin={me.isAdmin}
            onPienoSchermo={() => setAperto(false)}
          />
        </SheetContent>
      </Sheet>
    </>
  )
}

/** Pagina dell'Assistente AI: la stessa chat del pannello, a tutta altezza. */
export function AssistentePage() {
  const me = useMe()
  if (!me) return null
  return (
    <>
      <PageHeader />
      <Main fixed className='p-0 sm:p-0'>
        <div className='mx-auto flex min-h-0 w-full max-w-5xl flex-1 flex-col'>
          <PannelloAssistente admin={me.isAdmin} />
        </div>
      </Main>
    </>
  )
}

/** Senza onPienoSchermo il pannello è mostrato nella pagina dedicata, fuori dal riquadro laterale. */
function PannelloAssistente({
  admin,
  onPienoSchermo,
}: {
  admin: boolean
  onPienoSchermo?: () => void
}) {
  const nelPannello = onPienoSchermo !== undefined
  const Intestazione = nelPannello ? SheetHeader : 'div'
  const Titolo = nelPannello ? SheetTitle : 'h1'
  const Descrizione = nelPannello ? SheetDescription : 'p'
  const { t } = useI18n()
  const pathname = useRouterState({ select: (s) => s.location.pathname })
  const stato = useStatoAssistente()
  const attivo = stato.data === true
  const conversazioni = useConversazioni(attivo)
  // Senza una scelta esplicita si mostra la conversazione più recente.
  const { id: sceltaId, scegli: setConvId } = useConversazioneScelta()
  const convId = sceltaId ?? conversazioni.data?.[0]?.id ?? null
  const dettaglio = useConversazione(convId)
  const creaConversazione = useCreaConversazione()
  const invia = useInviaMessaggio(convId)
  const { conferma, annulla } = useDecidiAzione(convId)
  const adminAttivo = useAdminAssistente(admin)
  const imposta = useImpostaAdminAssistente()
  const [testo, setTesto] = useState('')
  const fondo = useRef<HTMLDivElement>(null)
  const messaggi = dettaglio.data?.messaggi
  const ultimoMessaggio = messaggi?.[messaggi.length - 1]
  const rispostaInCorso = dettaglio.data?.inElaborazione === true
  const occupato =
    invia.isPending ||
    rispostaInCorso ||
    conferma.isPending ||
    annulla.isPending

  useEffect(() => {
    fondo.current?.scrollIntoView({ block: 'end' })
  }, [dettaglio.data?.messaggi.length, invia.isPending])

  const nuova = async () => {
    try {
      const creata = await creaConversazione.mutateAsync()
      setConvId(creata.id)
    } catch (e) {
      toast.error(errorMessage(e))
    }
  }

  const inviaTesto = async () => {
    const pulito = testo.trim()
    if (!pulito || convId === null || occupato) return
    setTesto('')
    try {
      await invia.mutateAsync({
        testo: pulito,
        contesto: contestoDaPercorso(pathname),
      })
    } catch (e) {
      setTesto(pulito)
      toast.error(errorMessage(e))
    }
  }

  const decidi = async (
    azione: AzioneAssistente,
    scelta: 'conferma' | 'annulla'
  ) => {
    try {
      if (scelta === 'conferma') {
        await conferma.mutateAsync(azione.id)
        toast.success(t('assistente.eseguita'))
      } else {
        await annulla.mutateAsync(azione.id)
      }
    } catch (e) {
      toast.error(errorMessage(e))
    }
  }

  return (
    <>
      <Intestazione className='flex flex-col gap-1.5 border-b p-4'>
        <div
          className={cn(
            'flex items-start justify-between gap-2',
            nelPannello && 'pe-8'
          )}
        >
          <Titolo
            className={cn(
              'font-semibold text-foreground',
              !nelPannello && 'text-xl tracking-tight'
            )}
          >
            {t('assistente.titolo')}
          </Titolo>
          {nelPannello && (
            <Button asChild size='icon' variant='ghost' className='size-7'>
              <Link
                to='/assistente'
                onClick={onPienoSchermo}
                aria-label={t('assistente.pienoSchermo')}
                title={t('assistente.pienoSchermo')}
              >
                <Maximize2 className='size-4' />
              </Link>
            </Button>
          )}
        </div>
        <Descrizione className='text-sm text-muted-foreground'>
          {t('assistente.descrizione')}
        </Descrizione>
        <div className='flex items-center gap-2 pt-2'>
          <select
            aria-label={t('assistente.conversazioni')}
            className='h-8 min-w-0 flex-1 rounded-md border bg-background px-2 text-sm'
            value={convId ?? ''}
            disabled={!attivo || !conversazioni.data?.length}
            onChange={(e) => {
              setConvId(e.target.value ? Number(e.target.value) : null)
            }}
          >
            {convId === null && (
              <option value=''>{t('assistente.nessunaConversazione')}</option>
            )}
            {conversazioni.data?.map((c) => (
              <option key={c.id} value={c.id}>
                {c.titolo}
              </option>
            ))}
          </select>
          <Button
            type='button'
            size='sm'
            variant='outline'
            onClick={nuova}
            disabled={!attivo || creaConversazione.isPending}
          >
            <Plus className='size-4' />
            {t('assistente.nuova')}
          </Button>
        </div>
        {admin && (
          <label className='flex items-center justify-between gap-2 pt-2 text-sm'>
            {t('assistente.adminAttivo')}
            <Switch
              checked={adminAttivo.data === true}
              disabled={adminAttivo.data === undefined || imposta.isPending}
              onCheckedChange={(valore) => imposta.mutate(valore)}
            />
          </label>
        )}
      </Intestazione>

      {!attivo ? (
        <p className='p-6 text-sm text-muted-foreground'>
          {t('assistente.nonDisponibile')}
        </p>
      ) : convId === null ? (
        <p className='p-6 text-sm text-muted-foreground'>
          {t('assistente.benvenuto')}
        </p>
      ) : (
        <div className='flex min-h-0 flex-1 flex-col gap-3 overflow-y-auto p-4'>
          {dettaglio.data?.messaggi.map((m) => (
            <div
              key={m.id}
              className={cn(
                'flex flex-col gap-2',
                m.ruolo === 'utente' ? 'items-end' : 'items-start'
              )}
            >
              <div
                className={cn(
                  'max-w-[85%] rounded-lg px-3 py-2 text-base',
                  m.ruolo === 'utente'
                    ? 'bg-primary whitespace-pre-wrap text-primary-foreground'
                    : 'bg-muted'
                )}
              >
                {/* Il prompt dell'utente resta testo semplice; la risposta del modello è markdown. */}
                {m.ruolo === 'assistente' ? (
                  <MarkdownAssistente testo={m.contenuto} />
                ) : (
                  m.contenuto
                )}
              </div>
              {m.dati && <TabellaRicerca dati={m.dati} />}
            </div>
          ))}
          {dettaglio.data?.azioni.map((azione) => (
            <CartaAzione
              key={azione.id}
              azione={azione}
              disabilitata={occupato}
              onConferma={() => decidi(azione, 'conferma')}
              onAnnulla={() => decidi(azione, 'annulla')}
            />
          ))}
          {invia.isPending &&
            invia.variables &&
            !(
              ultimoMessaggio?.ruolo === 'utente' &&
              ultimoMessaggio.contenuto === invia.variables.testo
            ) && (
              // Il prompt inviato resta visibile mentre si attende la risposta: arriva nello storico solo a risposta pronta.
              <div className='flex flex-col items-end gap-2'>
                <div className='max-w-[85%] rounded-lg bg-primary px-3 py-2 text-base whitespace-pre-wrap text-primary-foreground'>
                  {invia.variables.testo}
                </div>
              </div>
            )}
          {(invia.isPending || rispostaInCorso) && !invia.attesaNascosta && (
            <AttesaRisposta onAnnulla={invia.annullaAttesa} />
          )}
          <div ref={fondo} />
        </div>
      )}

      {attivo && convId !== null && (
        <div className='flex items-end gap-2 border-t p-3'>
          <Textarea
            value={testo}
            placeholder={t('assistente.placeholder')}
            maxLength={4000}
            rows={2}
            className='min-h-0 resize-none md:text-base'
            onChange={(e) => setTesto(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && !e.shiftKey) {
                e.preventDefault()
                void inviaTesto()
              }
            }}
          />
          <Button
            type='button'
            size='icon'
            aria-label={t('assistente.invia')}
            onClick={inviaTesto}
            disabled={!testo.trim() || occupato}
          >
            <Send className='size-4' />
          </Button>
        </div>
      )}
    </>
  )
}

/** Proposta che richiede conferma esplicita: finché non è confermata non tocca nulla. */
function CartaAzione({
  azione,
  disabilitata,
  onConferma,
  onAnnulla,
}: {
  azione: AzioneAssistente
  disabilitata: boolean
  onConferma: () => void
  onAnnulla: () => void
}) {
  const { t } = useI18n()
  const inAttesa = azione.stato === 'in_attesa'
  return (
    <div className='rounded-lg border bg-card p-3 text-sm'>
      <div className='flex items-center justify-between gap-2'>
        <span className='text-xs font-medium text-muted-foreground'>
          {t(`assistente.tipo.${azione.tipo}`)}
        </span>
        <Badge variant='outline'>{t(`assistente.stato.${azione.stato}`)}</Badge>
      </div>
      <p className='mt-1 font-medium'>{azione.riepilogo}</p>
      <AnteprimaAzione azione={azione} />
      {azione.stato === 'eseguita' && <LinkRisultatoAzione azione={azione} />}
      {inAttesa && (
        <div className='mt-3 flex justify-end gap-2'>
          <Button
            type='button'
            size='sm'
            variant='outline'
            disabled={disabilitata}
            onClick={onAnnulla}
          >
            {t('assistente.annulla')}
          </Button>
          <Button
            type='button'
            size='sm'
            disabled={disabilitata}
            onClick={onConferma}
          >
            {t('assistente.conferma')}
          </Button>
        </div>
      )}
    </div>
  )
}

/** Apre ciò che la proposta confermata ha creato, così l'utente può verificarlo. */
function LinkRisultatoAzione({ azione }: { azione: AzioneAssistente }) {
  const { t } = useI18n()
  const r = parseJson(azione.risultato) as {
    risultato?: { id?: number; entita?: string; oggetto?: string }
  } | null
  const ris = r?.risultato ?? (r as { id?: number; entita?: string; oggetto?: string } | null)
  if (!ris || typeof ris.id !== 'number') return null
  const id = ris.id
  const classe = 'mt-2 inline-block text-primary hover:underline'
  const etichetta = t('assistente.apriCreato')
  if (azione.tipo === 'report')
    return (
      <Link to='/report/$id' params={{ id: String(id) }} className={classe}>
        {etichetta}
      </Link>
    )
  if (azione.tipo === 'dashboard')
    return (
      <Link to='/dashboard/$id' params={{ id: String(id) }} className={classe}>
        {etichetta}
      </Link>
    )
  if (azione.tipo === 'vista') {
    if (ris.entita === 'oggetto' && ris.oggetto)
      return (
        <Link to='/objects/$name' params={{ name: ris.oggetto }} search={{ v: id }} className={classe}>
          {etichetta}
        </Link>
      )
    return ris.entita === 'contatto' ? (
      <Link to='/contacts' search={{ v: id }} className={classe}>
        {etichetta}
      </Link>
    ) : (
      <Link to='/companies' search={{ v: id }} className={classe}>
        {etichetta}
      </Link>
    )
  }
  return null
}

function AnteprimaAzione({ azione }: { azione: AzioneAssistente }) {
  const { t } = useI18n()
  const dati = parseJson(azione.anteprima)
  if (!dati || typeof dati !== 'object') return null

  if (azione.tipo === 'email') {
    const e = dati as { a?: string; oggetto?: string; body?: string }
    return (
      <div className='mt-2 space-y-1 rounded-md bg-muted p-2 text-xs'>
        <p>
          <span className='font-medium'>{t('assistente.email.a')}:</span> {e.a}
        </p>
        <p>
          <span className='font-medium'>{t('assistente.email.oggetto')}:</span>{' '}
          {e.oggetto}
        </p>
        <p className='whitespace-pre-wrap'>{testoDaHtml(e.body ?? '')}</p>
      </div>
    )
  }

  if (azione.tipo === 'report') {
    const r = dati as {
      total: number
      colonne: { etichetta: string }[]
      righe: unknown[][]
    }
    return (
      <TabellaSemplice
        totale={r.total}
        intestazioni={r.colonne.map((c) => c.etichetta)}
        righe={r.righe.slice(0, 5)}
      />
    )
  }

  if (azione.tipo === 'vista') {
    const v = dati as {
      total: number
      columns: string[]
      rows: Record<string, unknown>[]
    }
    return (
      <TabellaSemplice
        totale={v.total}
        intestazioni={v.columns}
        righe={v.rows.slice(0, 5).map((r) => v.columns.map((c) => r[c]))}
      />
    )
  }

  return (
    <pre className='mt-2 max-h-40 overflow-auto rounded-md bg-muted p-2 text-xs'>
      {JSON.stringify(dati, null, 2).slice(0, 2000)}
    </pre>
  )
}

function TabellaRicerca({ dati }: { dati: DatiRicerca }) {
  const righe = dati.rows.slice(0, 20).map((r) => dati.columns.map((c) => r[c]))
  const { t } = useI18n()
  const ricercaRecord = dati.entita === 'contatto' || dati.entita === 'azienda'
  return (
    <TabellaSemplice
      totale={dati.total}
      intestazioni={ricercaRecord ? [...dati.columns, t('assistente.apriScheda')] : dati.columns}
      righe={righe}
      cella={(indice, colonna, valore) => {
        const testo = formatValore(valore)
        const link = dati.links?.[indice]?.[colonna]
        if (link && testo) {
          const classe = 'text-primary hover:underline'
          if (link.tipo === 'Oggetto' && link.oggetto)
            return (
              <Link to='/objects/$name/$id' params={{ name: link.oggetto, id: String(link.id) }} className={classe}>
                {testo}
              </Link>
            )
          return link.tipo === 'Contatto' ? (
            <Link to='/contacts/$id' params={{ id: String(link.id) }} className={classe}>
              {testo}
            </Link>
          ) : (
            <Link to='/companies/$id' params={{ id: String(link.id) }} className={classe}>
              {testo}
            </Link>
          )
        }
        const idJob = dati.rows[indice]?.id
        if (dati.entita === 'job' && colonna === 'id' && typeof idJob === 'number') {
          return (
            <Link to='/jobs/$id' params={{ id: String(idJob) }} className='text-primary hover:underline'>
              {testo}
            </Link>
          )
        }
        return testo
      }}
      linkPerRiga={ricercaRecord ? (indice) => {
        const id = dati.rows[indice]?.id
        if (typeof id !== 'number') return null
        return dati.entita === 'contatto' ? (
          <Link to='/contacts/$id' params={{ id: String(id) }} className='text-primary hover:underline'>
            {t('assistente.apriScheda')}
          </Link>
        ) : dati.entita === 'azienda' ? (
          <Link to='/companies/$id' params={{ id: String(id) }} className='text-primary hover:underline'>
            {t('assistente.apriScheda')}
          </Link>
        ) : null
      } : undefined}
    />
  )
}

function TabellaSemplice({
  totale,
  intestazioni,
  righe,
  linkPerRiga,
  cella,
}: {
  totale: number
  intestazioni: string[]
  righe: unknown[][]
  linkPerRiga?: (indice: number) => React.ReactNode
  /** Contenuto di una cella al posto del semplice testo (es. link alla scheda). */
  cella?: (riga: number, colonna: string, valore: unknown) => React.ReactNode
}) {
  const { t } = useI18n()
  return (
    <div className='mt-2 w-full max-w-[95%] space-y-1 text-xs'>
      <p className='text-muted-foreground'>
        {t('assistente.risultati', { total: totale })}
      </p>
      <div className='overflow-x-auto rounded-md border'>
        <table className='w-full'>
          <thead className='bg-muted'>
            <tr>
              {intestazioni.map((h) => (
                <th key={h} className='px-2 py-1 text-left font-medium'>
                  {h}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {righe.map((riga, i) => (
              <tr key={i} className='border-t'>
                {riga.map((valore, j) => (
                  <td key={j} className='px-2 py-1 align-top'>
                    {cella ? cella(i, intestazioni[j], valore) : formatValore(valore)}
                  </td>
                ))}
                {linkPerRiga && <td className='px-2 py-1 align-top'>{linkPerRiga(i)}</td>}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}

function formatValore(valore: unknown): string {
  if (valore === null || valore === undefined) return ''
  if (typeof valore === 'object') return JSON.stringify(valore)
  return String(valore)
}

function parseJson(testo: string | null): unknown {
  if (!testo) return null
  try {
    return JSON.parse(testo)
  } catch {
    return null
  }
}

/** Il corpo email proposto è HTML semplice: lo mostro come testo, senza renderizzare markup. */
function testoDaHtml(html: string): string {
  return html.replace(/<br\s*\/?>/gi, '\n').replace(/<[^>]+>/g, '')
}

/** Attesa della risposta: tempo trascorso, avviso se si allunga, pulsante per smettere di aspettare. */
function AttesaRisposta({ onAnnulla }: { onAnnulla: () => void }) {
  const { t } = useI18n()
  const [secondi, setSecondi] = useState(0)
  useEffect(() => {
    const id = setInterval(() => setSecondi((x) => x + 1), 1000)
    return () => clearInterval(id)
  }, [])
  return (
    <div className='grid gap-2 text-sm text-muted-foreground'>
      <p>{t('assistente.pensandoSecondi', { secondi })}</p>
      {secondi >= 15 && <p>{t('assistente.pensandoLento')}</p>}
      <Button variant='ghost' size='sm' className='w-fit' onClick={onAnnulla}>
        {t('assistente.annullaAttesa')}
      </Button>
    </div>
  )
}

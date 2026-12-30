import { useEffect, useMemo, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ChevronDown, Loader2, Zap } from 'lucide-react'
import { useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { rotteRecord } from '@/lib/record-routes'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useI18n } from '@/i18n/provider'
import { CampiForm, type CampoDef } from '@/features/entita/campi-form'
import { useSezioniAzienda, useSezioniContatto, useValoriPredefiniti } from '@/features/entita/definizioni'
import { disponiSezioni, useLayoutUtente } from '@/features/entita/layout'
import { type RecordCustom, useOggetto, useSchemaRelazioni } from '@/features/oggetti/api'
import { RelazioneInput } from '@/features/oggetti/relazioni'
import { risolviDefault } from '@/features/oggetti/default-data'

type Action = { id: number; etichetta: string; tipo: string; destinazione: { tipo: string; oggettoId: number | null; nome: string | null } }
type Prepared = { id: number; etichetta: string; tipo: string; destinazioneTipo: string; destinazioneOggettoId: number | null; destinazioneNome: string; destinazionePlurale: string; campi: Record<string, string | null>; relazioni: Record<string, number | null>; aziendaId: number | null; contesto: string }

export function AzioniRecordButtons({ tipo, id, oggettoId }: { tipo: 'azienda' | 'contatto' | 'oggetto'; id: number; oggettoId?: number | null }) {
  const { data: actions = [] } = useQuery({ queryKey: ['record-actions', tipo, oggettoId], queryFn: async () => (await api.get<Action[]>('/azioni', { params: { tipo, oggettoId: tipo === 'oggetto' ? oggettoId : undefined } })).data })
  const [prepared, setPrepared] = useState<Prepared | null>(null)
  const [loading, setLoading] = useState<number | null>(null)
  const prepare = async (action: Action) => {
    setLoading(action.id)
    try { setPrepared((await api.post<Prepared>(`/azioni/${action.id}/prepara/${id}`)).data) }
    catch (e) { toast.error(errorMessage(e)) }
    finally { setLoading(null) }
  }
  if (!actions.length) return null
  return <>
    <div className='flex flex-wrap gap-2' aria-label='Actions sul record'>
      {actions.length <= 3 ? actions.map((a) => <Button key={a.id} variant='outline' size='sm' onClick={() => void prepare(a)} disabled={loading !== null}><Zap />{a.etichetta}{loading === a.id && <Loader2 className='animate-spin' />}</Button>) : <DropdownMenu><DropdownMenuTrigger asChild><Button variant='outline' size='sm'><Zap /> Actions <ChevronDown /></Button></DropdownMenuTrigger><DropdownMenuContent align='end'>{actions.map((a) => <DropdownMenuItem key={a.id} onSelect={() => void prepare(a)}>{loading === a.id ? <Loader2 className='animate-spin' /> : <Zap />} {a.etichetta}</DropdownMenuItem>)}</DropdownMenuContent></DropdownMenu>}
    </div>
    {prepared && <CreateFromAction prepared={prepared} onClose={() => setPrepared(null)} />}
  </>
}

function CreateFromAction({ prepared, onClose }: { prepared: Prepared; onClose: () => void }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const aziende = useSezioniAzienda()
  const contatti = useSezioniContatto()
  const isContact = prepared.destinazioneTipo === 'contatto'
  const isObject = prepared.destinazioneTipo === 'oggetto'
  const { data: object } = useOggetto(prepared.destinazioneOggettoId ?? 0)
  // Stesso ordine della scheda di destinazione: il layout dell'Admin, senza i campi nascosti per il ruolo.
  const { data: layoutAzienda } = useLayoutUtente('azienda', prepared.destinazioneTipo === 'azienda')
  const { data: layoutContatto } = useLayoutUtente('contatto', isContact)
  const { data: layoutOggetto } = useLayoutUtente(object?.oggetto.name ?? '', isObject && !!object)
  const defaultAzienda = useValoriPredefiniti('Azienda')
  const defaultContatto = useValoriPredefiniti('Contatto')
  const { data: relationDefinitions = [] } = useSchemaRelazioni(prepared.destinazioneTipo, prepared.destinazioneOggettoId)
  const [relazioni, setRelazioni] = useState<Record<number, number | null>>(() => prepared.relazioni)
  useEffect(() => { setRelazioni(prepared.relazioni) }, [prepared.relazioni])
  const outgoing = relationDefinitions.filter((d) => d.sorgenteTipo === prepared.destinazioneTipo && d.sorgenteOggettoId === prepared.destinazioneOggettoId)
  const { data: companies = [] } = useQuery({
    queryKey: ['action-company-lookup'],
    enabled: isContact && prepared.aziendaId === null,
    queryFn: async () => (await api.get<{ id: number; titolo: string }[]>('/relazioni/lookup/azienda')).data,
  })
  const [aziendaId, setAziendaId] = useState<number | null>(prepared.aziendaId)
  const objectDefaults = useMemo(() => Object.fromEntries((object?.campi ?? []).filter((x) => x.attivo && x.default !== null).map((x) => [x.name, risolviDefault(x.tipo, x.default!)])), [object?.campi])
  const defaults = isObject ? objectDefaults : prepared.destinazioneTipo === 'azienda' ? (defaultAzienda ?? {}) : (defaultContatto ?? {})
  const values = useMemo(() => ({ ...defaults, ...Object.fromEntries(Object.entries(prepared.campi).flatMap(([key, value]) => value === null ? [] : [[key, value]])) }) as Record<string, string>, [defaults, prepared.campi])
  const customFields: CampoDef[] = (object?.campi ?? []).filter((x) => x.attivo).map((x) => ({ key: x.name, label: x.etichetta, tipo: x.tipo, opzioni: x.opzioni ?? undefined, obbligatorio: x.obbligatorio }))
  const customSections = [{ titolo: prepared.destinazioneNome, campi: customFields }]
  const sezioniBase = isObject ? customSections : prepared.destinazioneTipo === 'azienda' ? aziende : contatti
  const layoutDestinazione = isObject ? layoutOggetto : prepared.destinazioneTipo === 'azienda' ? layoutAzienda : layoutContatto
  const sections = sezioniBase && disponiSezioni(sezioniBase, layoutDestinazione, t('objectManager.layoutAltriCampi'))
  const save = async (changed: Record<string, string | null>) => {
    const campi = Object.fromEntries(Object.entries({ ...values, ...changed }).filter(([, v]) => v !== null && v !== ''))
    let recordId: number
    if (prepared.destinazioneTipo === 'azienda') {
      const response = await api.post<{ id: number }>('/aziende', { campi, azioneContesto: prepared.contesto })
      recordId = response.data.id
      await collega(recordId, relazioni, prepared.contesto)
      await qc.invalidateQueries({ queryKey: ['lista'] })
      toast.success('Azienda creata')
      onClose(); navigate({ to: rotteRecord.Azienda, params: { id: String(recordId) } }); return
    }
    if (isContact) {
      if (!aziendaId) { toast.error('Scegli l’azienda del nuovo contatto'); return }
      const response = await api.post<{ id: number }>('/contatti', { aziendaId, campi, azioneContesto: prepared.contesto })
      recordId = response.data.id
      await collega(recordId, relazioni, prepared.contesto)
      await qc.invalidateQueries({ queryKey: ['lista'] }); toast.success('Contatto creato')
      onClose(); navigate({ to: rotteRecord.Contatto, params: { id: String(recordId) } }); return
    }
    const response = await api.post<RecordCustom>(`/oggetti/${prepared.destinazioneOggettoId}/records`, { campi, relazioni, azioneContesto: prepared.contesto })
    recordId = response.data.id
    await qc.invalidateQueries({ queryKey: ['oggetto-query', prepared.destinazioneOggettoId] }); toast.success('Record creato')
    onClose(); navigate({ to: rotteRecord.Oggetto, params: { name: object?.oggetto.name ?? '', id: String(recordId) } })
  }
  const collega = async (targetId: number, selected: Record<number, number | null>, contesto: string) => {
    await Promise.all(Object.entries(selected).map(([defId, destination]) => api.put(`/relazioni/${defId}/record/${targetId}`, { destinazioneId: destination, azioneContesto: contesto })))
  }
  return <Dialog open onOpenChange={(open) => !open && onClose()}><DialogContent className='max-h-[90svh] overflow-y-auto sm:max-w-2xl'><DialogHeader><DialogTitle>{prepared.etichetta}</DialogTitle><DialogDescription>Nuovo record: {prepared.destinazioneNome}. I campi sono stati precompilati dal record corrente.</DialogDescription></DialogHeader>
    {isContact && prepared.aziendaId === null && <div className='grid gap-1.5'><Label htmlFor='action-company'>Azienda</Label><Select value={aziendaId ? String(aziendaId) : ''} onValueChange={(v) => setAziendaId(Number(v))}><SelectTrigger id='action-company'><SelectValue placeholder='Scegli un’azienda' /></SelectTrigger><SelectContent>{companies.map((c) => <SelectItem key={c.id} value={String(c.id)}>{c.titolo}</SelectItem>)}</SelectContent></Select></div>}
    {outgoing.length > 0 && <fieldset className='grid gap-4 rounded-md border p-3'><legend className='px-1 text-sm font-semibold'>Relazioni</legend>{outgoing.map((d) => <RelazioneInput key={d.id} def={d} value={relazioni[d.id] ?? null} onChange={(value) => setRelazioni((all) => ({ ...all, [d.id]: value }))} />)}</fieldset>}
    {sections ? <CampiForm sezioni={sections} valori={values} onCancel={onClose} onSubmit={save} submitLabel='Crea record' allowNoChanges /> : <div className='flex items-center gap-2 text-sm text-muted-foreground'><Loader2 className='animate-spin' /> Caricamento campi…</div>}
  </DialogContent></Dialog>
}

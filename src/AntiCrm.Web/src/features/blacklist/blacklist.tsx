import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { Link } from '@tanstack/react-router'
import { AlertTriangle, Ban } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from '@/components/ui/dialog'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Textarea } from '@/components/ui/textarea'

export type Contattabilita = {
  contattabile: boolean
  blocchi: { fonte: string; descrizione: string; data: string | null }[]
}

export type ContattiNonContattabili = {
  totale: number
  bloccati: { id: number; nome: string; motivo: string }[]
}

export type TipoRecord = 'contatti' | 'aziende'

const MOTIVI_UTENTE = ['Cliente', 'Partner', 'Concorrente', 'Altro'] as const

function etichettaMotivo(motivo: string, t: (key: string) => string) {
  const chiavi: Record<string, string> = {
    Cliente: 'suppressionList.reason.customer',
    Partner: 'suppressionList.reason.partner',
    Concorrente: 'suppressionList.reason.competitor',
    Altro: 'suppressionList.reason.other',
  }
  return chiavi[motivo] ? t(chiavi[motivo]) : motivo
}

/** Stato di contattabilità calcolato dal server (lista di esclusione e consensi): non si memorizza nel client. */
export function useContattabilita(tipo: TipoRecord, id: number) {
  return useQuery({
    queryKey: ['contattabilita', tipo, id],
    queryFn: async () =>
      (await api.get<Contattabilita>(`/${tipo}/${id}/contattabilita`)).data,
    enabled: Number.isFinite(id),
  })
}

/** Contatti di un'azienda non contattabili per ragioni proprie: servono a segnalarlo nella scheda dell'azienda. */
export function useContattiNonContattabili(aziendaId: number) {
  return useQuery({
    queryKey: ['contattabilita', 'aziende', aziendaId, 'contatti'],
    queryFn: async () =>
      (await api.get<ContattiNonContattabili>(`/aziende/${aziendaId}/contatti-non-contattabili`)).data,
    enabled: Number.isFinite(aziendaId),
  })
}

/** Avviso nella scheda azienda: quanti dei suoi contatti sono esclusi, chi e perché. Non compare se non ce ne sono. */
export function BannerContattiEsclusi({ dati }: { dati: ContattiNonContattabili | undefined }) {
  const { t } = useI18n()
  if (!dati || dati.bloccati.length === 0) return null
  return (
    <Alert>
      <AlertTriangle />
      <AlertTitle>
        {t('suppressionList.excludedContacts', { count: dati.bloccati.length, total: dati.totale })}
      </AlertTitle>
      <AlertDescription>
        <ul className='list-disc pl-4'>
          {dati.bloccati.map((c) => (
            <li key={c.id}>
              <Link to='/contacts/$id' params={{ id: String(c.id) }} className='font-medium underline-offset-4 hover:underline'>
                {c.nome}
              </Link>
              {` · ${c.motivo}`}
            </li>
          ))}
        </ul>
      </AlertDescription>
    </Alert>
  )
}

/** Avviso persistente, non chiudibile: dice perché non si deve contattare. */
export function BannerContattabilita({
  esito,
}: {
  esito: Contattabilita | undefined
}) {
  const { t } = useI18n()
  if (!esito || esito.contattabile) return null
  return (
    <Alert variant='destructive'>
      <AlertTriangle />
      <AlertTitle>{t('suppressionList.doNotContact')}</AlertTitle>
      <AlertDescription>
        <ul className='list-disc pl-4'>
          {esito.blocchi.map((b, i) => (
            <li key={i}>
              {b.descrizione}
              {b.data ? ` · ${formatDataOra(b.data)}` : ''}
            </li>
          ))}
        </ul>
      </AlertDescription>
    </Alert>
  )
}

/** Aggiunta dalla scheda: qualunque utente che vede il record può segnalarlo. Solo l'Admin rimuove. */
export function AggiungiListaEsclusione({
  tipo,
  id,
  disabilitato = false,
  motivoDisabilitato,
  soloIcona = false,
}: {
  tipo: TipoRecord
  id: number
  disabilitato?: boolean
  motivoDisabilitato?: string
  /** Nelle barre azioni: solo l'icona, con il nome come etichetta accessibile e nel suggerimento */
  soloIcona?: boolean
}) {
  const { t } = useI18n()
  const [aperto, setAperto] = useState(false)
  const [motivo, setMotivo] =
    useState<(typeof MOTIVI_UTENTE)[number]>('Cliente')
  const [note, setNote] = useState('')
  const qc = useQueryClient()
  const salva = useMutation({
    mutationFn: async () =>
      (
        await api.post(`/${tipo}/${id}/black-list`, {
          motivo,
          note: note.trim() || null,
        })
      ).data,
    onSuccess: () => {
      toast.success(t('suppressionList.addTo'))
      setAperto(false)
      setNote('')
      qc.invalidateQueries({ queryKey: ['contattabilita', tipo, id] })
      // Escludere un contatto cambia anche l'avviso «contatti non contattabili» nella scheda della sua azienda.
      qc.invalidateQueries({ queryKey: ['contattabilita', 'aziende'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <Dialog open={aperto} onOpenChange={setAperto}>
      <DialogTrigger asChild>
        {soloIcona ? (
          <Button
            variant='outline'
            size='icon'
            disabled={disabilitato}
            aria-label={t('suppressionList.title')}
            title={
              disabilitato ? motivoDisabilitato : t('suppressionList.title')
            }
          >
            <Ban />
          </Button>
        ) : (
          <Button
            variant='outline'
            size='sm'
            disabled={disabilitato}
            title={disabilitato ? motivoDisabilitato : undefined}
          >
            <Ban />
            {t('suppressionList.title')}
          </Button>
        )}
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t('suppressionList.addTo')}</DialogTitle>
          <DialogDescription>
            {t('suppressionList.addDescription')}
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-3'>
          <div className='grid gap-1.5'>
            <Label>{t('suppressionList.reason')}</Label>
            <Select
              value={motivo}
              onValueChange={(v) =>
                setMotivo(v as (typeof MOTIVI_UTENTE)[number])
              }
            >
              <SelectTrigger>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {MOTIVI_UTENTE.map((m) => (
                  <SelectItem key={m} value={m}>
                    {etichettaMotivo(m, t)}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='blacklist-note'>{t('suppressionList.note')}</Label>
            <Textarea
              id='blacklist-note'
              value={note}
              onChange={(e) => setNote(e.target.value)}
              placeholder={t('suppressionList.notePlaceholder')}
            />
          </div>
        </div>
        <DialogFooter>
          <Button onClick={() => salva.mutate()} disabled={salva.isPending}>
            {salva.isPending
              ? t('suppressionList.saving')
              : t('suppressionList.add')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

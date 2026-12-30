import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { Replace, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage, type Entita } from '@/lib/api'
import { formatNumero } from '@/lib/format'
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
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { ConfirmDialog } from '@/components/confirm-dialog'
import type { Selezione } from './entity-list'

type Modo = 'costante' | 'copiaCampo' | 'formula'
type Assegnazione = { campo: string; modo: Modo; valore: string }
type CampoScrivibile = { key: string; label: string; tipo: string }
type Differenza = {
  campo: string
  vecchio: string | null
  nuovo: string | null
}
type Riga = {
  id: number
  entitaId: number
  esito: string
  messaggio: string | null
  differenze: Differenza[]
}
type Testata = {
  id: number
  entita: string
  stato: string
  trovate: number
  modificate: number
  invariate: number
  saltate: number
  conflitti: number
  errori: number
  creatoIl: string
  applicatoIl: string | null
  ripristinatoIl: string | null
  assegnazioni: Assegnazione[]
}
type Dettaglio = { testata: Testata; righe: { totale: number; righe: Riga[] } }

const base = '/aggiornamenti-massivi'
const righeVisibili = 200

/** Aggiornamento massivo: assegna valori a uno o più campi della selezione, con anteprima e ripristino. */
export function AggiornamentoMassivoDialog({
  entita,
  oggettoId,
  fonte,
  selezione,
  n,
  aperto: apertoControllato,
  onAperturaChange,
  senzaTrigger = false,
}: {
  /** Entità core. Con `oggettoId` si aggiornano invece i record di un oggetto custom, con `fonte` Lead o Opportunità. */
  entita?: Entita
  oggettoId?: number
  fonte?: 'lead' | 'opportunita'
  selezione: Selezione
  n: number
  /** Apertura controllata dal chiamante (per esempio dalla pagina amministrativa). */
  aperto?: boolean
  onAperturaChange?: (aperto: boolean) => void
  /** Senza pulsante: il dialogo si apre solo tramite `aperto`. */
  senzaTrigger?: boolean
}) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [apertoInterno, setApertoInterno] = useState(false)
  const aperto = apertoControllato ?? apertoInterno
  const setAperto = (valore: boolean) => {
    if (apertoControllato === undefined) setApertoInterno(valore)
    onAperturaChange?.(valore)
  }
  const [assegnazioni, setAssegnazioni] = useState<Assegnazione[]>([
    { campo: '', modo: 'costante', valore: '' },
  ])
  const [lotto, setLotto] = useState<Dettaglio | null>(null)
  const [conferma, setConferma] = useState<'applica' | 'ripristina' | null>(
    null
  )
  const apiEntita =
    fonte ??
    (oggettoId !== undefined
      ? 'oggetto'
      : entita === 'Azienda'
        ? 'azienda'
        : 'contatto')

  const campi = useQuery({
    queryKey: ['campi-massivi', apiEntita, oggettoId],
    queryFn: async () =>
      (
        await api.get<CampoScrivibile[]>(`${base}/campi/${apiEntita}`, {
          params: { oggettoId },
        })
      ).data,
    enabled: aperto,
  })
  const storico = useQuery({
    queryKey: ['lotti-massivi', apiEntita, oggettoId],
    queryFn: async () =>
      (
        await api.get<Testata[]>(`${base}/`, {
          params: { entita: apiEntita, oggettoId },
        })
      ).data,
    enabled: aperto,
  })

  const aggiornaLista = () => {
    qc.invalidateQueries({ queryKey: ['lista'] })
    qc.invalidateQueries({ queryKey: ['oggetto-query'] })
    qc.invalidateQueries({ queryKey: ['leads'] })
    qc.invalidateQueries({ queryKey: ['opportunita'] })
    qc.invalidateQueries({ queryKey: ['lotti-massivi', apiEntita] })
  }
  const errore = (e: unknown) => toast.error(errorMessage(e))

  const anteprima = useMutation({
    mutationFn: async () =>
      (
        await api.post<Dettaglio>(`${base}/anteprima`, {
          entita: apiEntita,
          oggettoCustomId: oggettoId,
          selezione: { ids: selezione.ids, query: selezione.query },
          assegnazioni,
        })
      ).data,
    onSuccess: setLotto,
    onError: errore,
  })

  const azione = useMutation({
    mutationFn: async ({
      id,
      nome,
    }: {
      id: number
      nome: 'applica' | 'annulla' | 'ripristina'
    }) => (await api.post<Dettaglio>(`${base}/${id}/${nome}`, {})).data,
    onSuccess: (d, { nome }) => {
      setLotto(d)
      aggiornaLista()
      if (nome === 'applica')
        toast.success(
          t('bulk.applicato', { count: formatNumero(d.testata.modificate) })
        )
      if (nome === 'ripristina') toast.success(t('bulk.ripristinato'))
    },
    onError: errore,
  })

  const apri = useMutation({
    mutationFn: async (id: number) =>
      (await api.get<Dettaglio>(`${base}/${id}`)).data,
    onSuccess: setLotto,
    onError: errore,
  })

  const nomeCampo = (key: string) =>
    campi.data?.find((c) => c.key === key)?.label ?? key
  const aggiorna = (i: number, parte: Partial<Assegnazione>) =>
    setAssegnazioni((prev) =>
      prev.map((a, k) => (k === i ? { ...a, ...parte } : a))
    )
  const pronta = assegnazioni.every((a) => a.campo !== '')
  const testata = lotto?.testata
  const righe = lotto?.righe.righe ?? []

  return (
    <>
      {!senzaTrigger && (
        <Button size='sm' variant='outline' onClick={() => setAperto(true)}>
          <Replace />
          {t('bulk.trigger')}
        </Button>
      )}
      <Dialog
        open={aperto}
        onOpenChange={(o) => {
          setAperto(o)
          if (!o) setLotto(null)
        }}
      >
        <DialogContent className='max-h-[85vh] overflow-y-auto sm:max-w-3xl'>
          <DialogHeader>
            <DialogTitle>{t('bulk.title')}</DialogTitle>
            <DialogDescription>
              {t('bulk.description', { count: formatNumero(n) })}
            </DialogDescription>
          </DialogHeader>

          {!testata && (
            <div className='flex flex-col gap-3'>
              {assegnazioni.map((a, i) => (
                <div
                  key={i}
                  className='grid gap-2 sm:grid-cols-[1fr_1fr_1.5fr_auto] sm:items-start'
                >
                  <Select
                    value={a.campo || undefined}
                    onValueChange={(v) => aggiorna(i, { campo: v })}
                  >
                    <SelectTrigger aria-label={t('bulk.campo')}>
                      <SelectValue placeholder={t('bulk.campo')} />
                    </SelectTrigger>
                    <SelectContent>
                      {campi.data?.map((c) => (
                        <SelectItem key={c.key} value={c.key}>
                          {c.label}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  <Select
                    value={a.modo}
                    onValueChange={(v) =>
                      aggiorna(i, { modo: v as Modo, valore: '' })
                    }
                  >
                    <SelectTrigger aria-label={t('bulk.modo')}>
                      <SelectValue />
                    </SelectTrigger>
                    <SelectContent>
                      <SelectItem value='costante'>
                        {t('bulk.modoCostante')}
                      </SelectItem>
                      <SelectItem value='copiaCampo'>
                        {t('bulk.modoCopia')}
                      </SelectItem>
                      <SelectItem value='formula'>
                        {t('bulk.modoFormula')}
                      </SelectItem>
                    </SelectContent>
                  </Select>
                  {a.modo === 'copiaCampo' ? (
                    <Select
                      value={a.valore || undefined}
                      onValueChange={(v) => aggiorna(i, { valore: v })}
                    >
                      <SelectTrigger aria-label={t('bulk.valore')}>
                        <SelectValue placeholder={t('bulk.campoSorgente')} />
                      </SelectTrigger>
                      <SelectContent>
                        {campi.data?.map((c) => (
                          <SelectItem key={c.key} value={c.key}>
                            {c.label}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  ) : (
                    <div className='flex flex-col gap-1'>
                      <Input
                        aria-label={t('bulk.valore')}
                        className={
                          a.modo === 'formula' ? 'font-mono' : undefined
                        }
                        value={a.valore}
                        onChange={(e) =>
                          aggiorna(i, { valore: e.target.value })
                        }
                      />
                      {a.modo === 'formula' && (
                        <span className='text-xs text-muted-foreground'>
                          {t('bulk.hintFormula')}
                        </span>
                      )}
                    </div>
                  )}
                  <Button
                    variant='ghost'
                    size='icon'
                    aria-label={t('bulk.rimuovi')}
                    disabled={assegnazioni.length === 1}
                    onClick={() =>
                      setAssegnazioni((prev) => prev.filter((_, k) => k !== i))
                    }
                  >
                    <Trash2 />
                  </Button>
                </div>
              ))}
              <div>
                <Button
                  variant='outline'
                  size='sm'
                  onClick={() =>
                    setAssegnazioni((prev) => [
                      ...prev,
                      { campo: '', modo: 'costante', valore: '' },
                    ])
                  }
                >
                  {t('bulk.aggiungiCampo')}
                </Button>
              </div>
            </div>
          )}

          {testata && (
            <div className='flex flex-col gap-3'>
              <div className='flex flex-wrap items-center gap-2'>
                <Badge variant='outline'>
                  {t(`bulk.stato.${testata.stato}`)}
                </Badge>
                <span className='text-sm text-muted-foreground'>
                  {t('bulk.riepilogo', {
                    trovate: formatNumero(testata.trovate),
                    modificate: formatNumero(testata.modificate),
                    invariate: formatNumero(testata.invariate),
                    saltate: formatNumero(testata.saltate),
                    conflitti: formatNumero(testata.conflitti),
                    errori: formatNumero(testata.errori),
                  })}
                </span>
              </div>
              <div className='text-sm'>
                {testata.assegnazioni.map((a) => (
                  <div key={a.campo}>
                    <strong>{nomeCampo(a.campo)}</strong> ←{' '}
                    {a.modo === 'costante'
                      ? a.valore || '∅'
                      : `${t(`bulk.modo_${a.modo}`)}: ${a.valore}`}
                  </div>
                ))}
              </div>
              {righe.length > 0 && (
                <div className='rounded-md border'>
                  <Table>
                    <TableHeader>
                      <TableRow>
                        <TableHead>{t('bulk.record')}</TableHead>
                        <TableHead>{t('bulk.esitoHead')}</TableHead>
                        <TableHead>{t('bulk.dettagli')}</TableHead>
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {righe.map((r) => (
                        <TableRow key={r.id}>
                          <TableCell className='tabular-nums'>
                            #{r.entitaId}
                          </TableCell>
                          <TableCell>
                            <Badge
                              variant={
                                r.esito === 'Modificato' ||
                                r.esito === 'Ripristinato'
                                  ? 'default'
                                  : 'secondary'
                              }
                            >
                              {t(
                                r.esito === 'Modificato' &&
                                  testata?.stato !== 'Anteprima'
                                  ? 'bulk.esito.Applicato'
                                  : `bulk.esito.${r.esito}`
                              )}
                            </Badge>
                          </TableCell>
                          <TableCell className='text-sm'>
                            {r.messaggio && (
                              <div className='text-destructive'>
                                {r.messaggio}
                              </div>
                            )}
                            {r.differenze.map((d) => (
                              <div key={d.campo}>
                                {nomeCampo(d.campo)}: {d.vecchio ?? '∅'} →{' '}
                                {d.nuovo ?? '∅'}
                              </div>
                            ))}
                          </TableCell>
                        </TableRow>
                      ))}
                    </TableBody>
                  </Table>
                </div>
              )}
              {lotto && lotto.righe.totale > righeVisibili && (
                <span className='text-xs text-muted-foreground'>
                  {t('bulk.troncato', {
                    mostrati: formatNumero(righeVisibili),
                    totale: formatNumero(lotto.righe.totale),
                  })}
                </span>
              )}
            </div>
          )}

          <div className='flex flex-col gap-4 border-t pt-4'>
            <div>
              <h3 className='mb-2 text-sm font-medium'>{t('bulk.storico')}</h3>
              {storico.data?.length ? (
                <ul className='flex flex-col gap-1 text-sm'>
                  {storico.data.map((l) => (
                    <li
                      key={l.id}
                      className='flex flex-wrap items-center gap-2'
                    >
                      <span className='tabular-nums'>#{l.id}</span>
                      <span className='text-muted-foreground'>
                        {new Date(l.creatoIl).toLocaleString()}
                      </span>
                      <Badge variant='outline'>
                        {t(`bulk.stato.${l.stato}`)}
                      </Badge>
                      <Button
                        size='sm'
                        variant='ghost'
                        onClick={() => apri.mutate(l.id)}
                      >
                        {t('bulk.apri')}
                      </Button>
                    </li>
                  ))}
                </ul>
              ) : (
                <span className='text-sm text-muted-foreground'>
                  {t('bulk.nessunLotto')}
                </span>
              )}
            </div>
          </div>

          <DialogFooter className='gap-2'>
            {!testata && (
              <Button
                onClick={() => anteprima.mutate()}
                disabled={!pronta || anteprima.isPending || campi.isLoading}
              >
                {t('bulk.anteprima')}
              </Button>
            )}
            {testata?.stato === 'Anteprima' && (
              <>
                <Button variant='ghost' onClick={() => setLotto(null)}>
                  {t('bulk.modificaAssegnazioni')}
                </Button>
                <Button
                  variant='outline'
                  onClick={() =>
                    azione.mutate({ id: testata.id, nome: 'annulla' })
                  }
                >
                  {t('bulk.annullaAnteprima')}
                </Button>
                <Button
                  disabled={testata.modificate === 0 || azione.isPending}
                  onClick={() => setConferma('applica')}
                >
                  {t('bulk.applica')}
                </Button>
              </>
            )}
            {testata?.stato === 'Applicato' && (
              <Button
                variant='outline'
                disabled={azione.isPending}
                onClick={() => setConferma('ripristina')}
              >
                {t('bulk.ripristina')}
              </Button>
            )}
          </DialogFooter>

          {testata && (
            <ConfirmDialog
              open={conferma !== null}
              onOpenChange={(o) => !o && setConferma(null)}
              title={
                conferma === 'applica'
                  ? t('bulk.applica')
                  : t('bulk.ripristina')
              }
              desc={
                conferma === 'applica'
                  ? t('bulk.confermaApplica', {
                      count: formatNumero(testata.modificate),
                    })
                  : t('bulk.confermaRipristina')
              }
              confirmText={t('common.confirm')}
              isLoading={azione.isPending}
              handleConfirm={() => {
                if (conferma)
                  azione.mutate({
                    id: testata.id,
                    nome: conferma === 'applica' ? 'applica' : 'ripristina',
                  })
                setConferma(null)
              }}
            />
          )}
        </DialogContent>
      </Dialog>
    </>
  )
}

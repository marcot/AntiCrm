import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { AlertTriangle, Loader2, Mail, Send } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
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
import { ActionTooltip } from '@/components/action-tooltip'
import { ConfirmDialog } from '@/components/confirm-dialog'
import {
  chiaveSenzaTipo,
  etichettaTipoGruppo,
} from '@/features/email-templates/model'
import type { Selezione } from '@/features/entita/entity-list'

type TemplateRef = { id: number; nome: string; tipoAzienda: string | null }
type Gruppo = {
  tipo: string
  aziende: number
  templateSpecifico: TemplateRef | null
  templateProposto: TemplateRef | null
  warning: boolean
}
type Anteprima = {
  totale: number
  senzaContattoConEmail: number
  nonDaValutare: number
  gruppi: Gruppo[]
  templates: TemplateRef[]
  motivi: { codice: string; messaggio: string; dettagli: string }[]
  invioDiretto?: boolean
}

/**
 * «Crea bozze Outlook» (o «Invia email da Outlook») sulle aziende selezionate: prima l'elenco per Tipo azienda
 * con il template che verrà usato (modificabile, con warning se manca quello specifico), poi un job in background crea le
 * bozze o invia le email senza altre interazioni. Con `invio` il pulsante compare solo se l'Admin ha abilitato l'invio diretto.
 */
export function BozzeOutlookDialog({
  selezione,
  n,
  onDone,
  invio = false,
}: {
  selezione: Selezione
  n: number
  onDone?: () => void
  invio?: boolean
}) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const office365 = useQuery({
    queryKey: ['auth', 'office365'],
    enabled: invio,
    queryFn: async () =>
      (await api.get<{ invioDiretto?: boolean }>('/email')).data,
  })
  const [aperto, setAperto] = useState(false)
  // Le scelte dell'utente prevalgono sul template proposto dal server per ogni tipo.
  const [modifiche, setModifiche] = useState<Record<string, number>>({})
  const [confermaInvio, setConfermaInvio] = useState(false)

  const anteprima = useQuery({
    queryKey: ['bozze-outlook', 'anteprima', selezione.ids, selezione.query],
    enabled: aperto,
    gcTime: 0,
    queryFn: async () => {
      return (
        await api.post<Anteprima>('/jobs/bozze-outlook/anteprima', {
          selezione: { ids: selezione.ids, query: selezione.query },
        })
      ).data
    },
  })

  const crea = useMutation({
    mutationFn: async (invioDiretto: boolean) =>
      (
        await api.post<{ job: { id: number; descrizione: string | null } }>(
          '/jobs/bozze-outlook',
          {
            selezione: { ids: selezione.ids, query: selezione.query },
            templatePerTipo: scelte,
            invioDiretto,
          }
        )
      ).data,
    onSuccess: (r) => {
      qc.invalidateQueries({ queryKey: ['jobs'] })
      toast.success(
        <span>
          {r.job.descrizione ?? t('outlookJob.queued')}{' '}
          <Link
            to='/jobs/$id'
            params={{ id: String(r.job.id) }}
            className='underline'
          >
            {t('enrichment.followProgress')}
          </Link>
        </span>
      )
      setConfermaInvio(false)
      setAperto(false)
      onDone?.()
    },
    onError: (e) => {
      setConfermaInvio(false)
      toast.error(errorMessage(e))
    },
  })

  const dati = anteprima.data
  const scelte: Record<string, number> = {
    ...Object.fromEntries(
      (dati?.gruppi ?? [])
        .filter((g) => g.templateProposto)
        .map((g) => [g.tipo, g.templateProposto!.id])
    ),
    ...modifiche,
  }
  const nessunTemplate = dati !== undefined && dati.templates.length === 0
  const tipiSenzaScelta =
    dati?.gruppi.filter((g) => scelte[g.tipo] === undefined).length ?? 0
  const bloccato =
    !dati ||
    dati.motivi.length > 0 ||
    nessunTemplate ||
    tipiSenzaScelta > 0 ||
    crea.isPending

  if (invio && office365.data?.invioDiretto !== true) return null
  const etichetta = invio ? t('outlookJob.sendButton') : t('outlookJob.button')

  return (
    <>
      <ActionTooltip label={etichetta}>
        <Button
          variant='outline'
          size='icon'
          aria-label={etichetta}
          onClick={() => {
            setModifiche({})
            setAperto(true)
          }}
        >
          {invio ? <Send /> : <Mail />}
        </Button>
      </ActionTooltip>
      <Dialog open={aperto} onOpenChange={setAperto}>
        <DialogContent className='flex max-h-[90vh] w-[96vw] max-w-none flex-col overflow-hidden sm:max-w-3xl'>
          <DialogHeader>
            <DialogTitle>
              {invio ? t('outlookJob.sendTitle') : t('outlookJob.title')}
            </DialogTitle>
            <DialogDescription>
              {invio ? t('outlookJob.sendHint') : t('outlookJob.description')}
            </DialogDescription>
          </DialogHeader>
          <div className='grid min-h-0 flex-1 gap-3 overflow-y-auto py-2'>
            {anteprima.isLoading ? (
              <p className='flex items-center gap-2 text-sm text-muted-foreground'>
                <Loader2 className='size-4 animate-spin' />
                {t('outlookJob.loading')}
              </p>
            ) : null}
            {anteprima.isError ? (
              <Alert variant='destructive'>
                <AlertTriangle />
                <AlertDescription>
                  {errorMessage(anteprima.error)}
                </AlertDescription>
              </Alert>
            ) : null}
            {dati ? (
              <>
                <div className='grid gap-1 text-sm'>
                  <p className='font-medium'>
                    {t('outlookJob.summary', {
                      count: formatNumero(dati.totale ?? n),
                    })}
                  </p>
                  {dati.senzaContattoConEmail > 0 ? (
                    <p className='text-muted-foreground'>
                      {t('outlookJob.noEmail', {
                        count: formatNumero(dati.senzaContattoConEmail),
                      })}
                    </p>
                  ) : null}
                  {dati.nonDaValutare > 0 ? (
                    <p className='text-muted-foreground'>
                      {t('outlookJob.notToEvaluate', {
                        count: formatNumero(dati.nonDaValutare),
                      })}
                    </p>
                  ) : null}
                </div>
                {dati.motivi.length > 0 ? (
                  <Alert variant='destructive'>
                    <AlertTriangle />
                    <AlertDescription className='grid gap-2'>
                      <p className='font-medium'>
                        {t('outlookJob.unavailable')}
                      </p>
                      <ul className='grid gap-2'>
                        {dati.motivi.map((m) => (
                          <li key={m.codice}>
                            {m.messaggio}
                            <code className='mt-0.5 block rounded bg-muted px-2 py-1 text-xs [overflow-wrap:anywhere]'>
                              [{m.codice}] {m.dettagli}
                            </code>
                          </li>
                        ))}
                      </ul>
                      <Link
                        to='/impostazioni-utente/office365'
                        className='underline underline-offset-4'
                      >
                        Impostazioni › Office 365
                      </Link>
                    </AlertDescription>
                  </Alert>
                ) : null}
                {nessunTemplate ? (
                  <Alert variant='destructive'>
                    <AlertTriangle />
                    <AlertDescription>
                      {t('outlookJob.noTemplates')}{' '}
                      <Link
                        to='/impostazioni-utente/email-templates'
                        className='underline underline-offset-4'
                      >
                        Template email
                      </Link>
                    </AlertDescription>
                  </Alert>
                ) : (
                  <Table>
                    <TableHeader>
                      <TableRow>
                        <TableHead>{t('outlookJob.type')}</TableHead>
                        <TableHead className='text-right'>
                          {t('outlookJob.companies')}
                        </TableHead>
                        <TableHead>{t('outlookJob.template')}</TableHead>
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {dati.gruppi.map((g) => (
                        <TableRow key={g.tipo}>
                          <TableCell className='font-medium'>
                            <span className='flex items-center gap-2'>
                              {g.tipo === chiaveSenzaTipo
                                ? t('outlookJob.unclassified')
                                : etichettaTipoGruppo(g.tipo)}
                              {g.warning ? (
                                <ActionTooltip
                                  label={t('outlookJob.warning', {
                                    name: g.templateProposto?.nome ?? '—',
                                  })}
                                >
                                  <AlertTriangle
                                    className='size-4 text-amber-500'
                                    aria-label={t('outlookJob.warning', {
                                      name: g.templateProposto?.nome ?? '—',
                                    })}
                                  />
                                </ActionTooltip>
                              ) : null}
                            </span>
                          </TableCell>
                          <TableCell className='text-right tabular-nums'>
                            {formatNumero(g.aziende)}
                          </TableCell>
                          <TableCell>
                            <Select
                              value={
                                scelte[g.tipo] === undefined
                                  ? undefined
                                  : String(scelte[g.tipo])
                              }
                              onValueChange={(v) =>
                                setModifiche((s) => ({
                                  ...s,
                                  [g.tipo]: Number(v),
                                }))
                              }
                            >
                              <SelectTrigger
                                className='w-full min-w-48'
                                aria-label={`${t('outlookJob.template')} ${g.tipo}`}
                              >
                                <SelectValue />
                              </SelectTrigger>
                              <SelectContent>
                                {dati.templates.map((tpl) => (
                                  <SelectItem
                                    key={tpl.id}
                                    value={String(tpl.id)}
                                  >
                                    {tpl.nome}
                                  </SelectItem>
                                ))}
                              </SelectContent>
                            </Select>
                          </TableCell>
                        </TableRow>
                      ))}
                    </TableBody>
                  </Table>
                )}
              </>
            ) : null}
          </div>
          <DialogFooter>
            <Button variant='outline' onClick={() => setAperto(false)}>
              {t('common.cancel')}
            </Button>
            {invio ? (
              <Button
                disabled={bloccato || dati?.invioDiretto !== true}
                onClick={() => setConfermaInvio(true)}
              >
                {t('outlookJob.send')}
              </Button>
            ) : (
              <Button disabled={bloccato} onClick={() => crea.mutate(false)}>
                {crea.isPending
                  ? t('outlookJob.creating')
                  : t('outlookJob.create')}
              </Button>
            )}
          </DialogFooter>
        </DialogContent>
      </Dialog>
      <ConfirmDialog
        open={confermaInvio}
        onOpenChange={(o) => !o && setConfermaInvio(false)}
        title={t('outlookJob.sendConfirmTitle', {
          count: formatNumero(dati?.totale ?? n),
        })}
        desc={t('outlookJob.sendConfirm')}
        confirmText={t('outlookJob.send')}
        isLoading={crea.isPending}
        handleConfirm={() => crea.mutate(true)}
      />
    </>
  )
}

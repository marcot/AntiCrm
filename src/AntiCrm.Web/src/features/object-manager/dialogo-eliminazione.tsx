import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatNumero } from '@/lib/format'
import {
  AlertDialog,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/ui/alert-dialog'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { type CampoOm, type OggettoOm } from './api'

type ImpattoOggetto = {
  record: number
  campi: number
  relazioni: number
  collegamentiRecord: number
  viste: number
  regole: number
  azioni: number
  campiCalcolati: number
  report: string[]
  dashboard: string[]
}

type ImpattoCampo = {
  name: string
  origine: string
  valori: number
  dipendenze: string[]
  bloccato: boolean
  motivo: string | null
}

type Props =
  | {
      tipo: 'oggetto'
      oggetto: OggettoOm
      onClose: () => void
      onEliminato: () => void
    }
  | {
      tipo: 'campo'
      oggetto: OggettoOm
      campo: CampoOm
      onClose: () => void
      onEliminato: () => void
    }

/**
 * Eliminazione di un oggetto o di un campo custom con l'impatto in vista. Il pulsante si abilita solo quando
 * l'Admin digita il Developer Name dell'elemento: è il controllo contro le cancellazioni per errore.
 */
export function DialogoEliminazione(props: Props) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [conferma, setConferma] = useState('')
  const nomeElemento =
    props.tipo === 'oggetto' ? props.oggetto.name : props.campo.name
  const base = `/admin/object-manager/oggetti/${props.oggetto.name}`
  const percorsoImpatto =
    props.tipo === 'oggetto'
      ? `${base}/impatto`
      : `${base}/campi/${props.campo.name}/impatto`

  const impatto = useQuery({
    queryKey: ['om', 'impatto', percorsoImpatto],
    queryFn: async () =>
      (await api.get<ImpattoOggetto | ImpattoCampo>(percorsoImpatto)).data,
  })

  const elimina = useMutation({
    mutationFn: async () =>
      api.delete(
        props.tipo === 'oggetto' ? base : `${base}/campi/${props.campo.name}`,
        { params: { conferma: nomeElemento } }
      ),
    onSuccess: () => {
      toast.success(
        t(
          props.tipo === 'oggetto'
            ? 'objectManager.oggettoEliminato'
            : 'objectManager.campoEliminato'
        )
      )
      for (const key of [
        ['om', 'oggetti'],
        ['om', 'campi', props.oggetto.name],
        ['admin-oggetti'],
        ['oggetti'],
        ['catalogo'],
        ['import', 'target'],
        ['campi-custom'],
        ['schema-relazioni'],
      ])
        qc.invalidateQueries({ queryKey: key })
      props.onEliminato()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const bloccato =
    props.tipo === 'campo' &&
    impatto.data &&
    'bloccato' in impatto.data &&
    impatto.data.bloccato
  // Report e dashboard che usano l'oggetto bloccano l'eliminazione: l'Admin deve prima rivederli o eliminarli.
  const usatoDaReportODashboard =
    props.tipo === 'oggetto' &&
    impatto.data !== undefined &&
    'dashboard' in impatto.data &&
    (impatto.data.report.length > 0 || impatto.data.dashboard.length > 0)
  const puoEliminare =
    !bloccato &&
    !usatoDaReportODashboard &&
    conferma === nomeElemento &&
    !elimina.isPending

  return (
    <AlertDialog open onOpenChange={(open) => !open && props.onClose()}>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>
            {t(
              props.tipo === 'oggetto'
                ? 'objectManager.eliminaTitoloOggetto'
                : 'objectManager.eliminaTitoloCampo'
            )}
            : {nomeElemento}
          </AlertDialogTitle>
          <AlertDialogDescription asChild>
            <div className='grid gap-3 text-sm'>
              <p className='font-medium text-destructive'>
                {t('objectManager.eliminaAvviso')}
              </p>
              {impatto.isLoading && <p>{t('objectManager.caricamento')}</p>}
              {impatto.data && 'record' in impatto.data && (
                <Impatto oggetto={impatto.data} />
              )}
              {impatto.data && 'valori' in impatto.data && (
                <ImpattoCampoView campo={impatto.data} />
              )}
              <p>{t('objectManager.eliminaCestino')}</p>
              {!bloccato && !usatoDaReportODashboard && (
                <div className='grid gap-1.5'>
                  <Label htmlFor='conferma-eliminazione'>
                    {t('objectManager.eliminaConferma')}
                  </Label>
                  <Input
                    id='conferma-eliminazione'
                    className='font-mono'
                    value={conferma}
                    placeholder={nomeElemento}
                    onChange={(e) => setConferma(e.target.value)}
                    autoComplete='off'
                  />
                </div>
              )}
            </div>
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <Button variant='outline' onClick={props.onClose}>
            {t('objectManager.annulla')}
          </Button>
          <Button
            variant='destructive'
            disabled={!puoEliminare}
            onClick={() => elimina.mutate()}
          >
            {t('objectManager.eliminaAzione')}
          </Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  )
}

function Impatto({ oggetto: i }: { oggetto: ImpattoOggetto }) {
  const { t } = useI18n()
  const righe: [string, number][] = [
    [t('objectManager.impattoRecord'), i.record],
    [t('objectManager.impattoCampi'), i.campi],
    [t('objectManager.impattoRelazioni'), i.relazioni],
    [t('objectManager.impattoCollegamenti'), i.collegamentiRecord],
    [t('objectManager.impattoViste'), i.viste],
    [t('objectManager.impattoRegole'), i.regole],
    [t('objectManager.impattoAzioni'), i.azioni],
    [t('objectManager.impattoCampiCalcolati'), i.campiCalcolati],
  ]
  return (
    <div className='grid gap-2'>
      <ul className='grid grid-cols-2 gap-x-4 gap-y-1'>
        {righe
          .filter(([, n]) => n > 0)
          .map(([etichetta, n]) => (
            <li key={etichetta}>
              {etichetta}:{' '}
              <span className='tabular-nums'>{formatNumero(n)}</span>
            </li>
          ))}
      </ul>
      {i.report.length > 0 && (
        <div>
          <p className='font-medium'>{t('objectManager.impattoReport')}</p>
          <ul className='list-disc ps-5'>
            {i.report.map((r, n) => (
              <li key={`${n}-${r}`}>{r}</li>
            ))}
          </ul>
        </div>
      )}
      {i.dashboard.length > 0 && (
        <div>
          <p className='font-medium'>{t('objectManager.impattoDashboard')}</p>
          <ul className='list-disc ps-5'>
            {i.dashboard.map((d, n) => (
              <li key={`${n}-${d}`}>{d}</li>
            ))}
          </ul>
        </div>
      )}
      {(i.report.length > 0 || i.dashboard.length > 0) && (
        <p className='font-medium text-destructive'>
          {t('objectManager.eliminaBloccataUso')}
        </p>
      )}
    </div>
  )
}

function ImpattoCampoView({ campo: i }: { campo: ImpattoCampo }) {
  const { t } = useI18n()
  if (i.bloccato) return <p>{i.motivo}</p>
  return (
    <div className='grid gap-2'>
      <p>
        {t('objectManager.impattoValori')}:{' '}
        <span className='tabular-nums'>{formatNumero(i.valori)}</span>
      </p>
      {i.dipendenze.length > 0 && (
        <div>
          <p className='font-medium'>{t('objectManager.impattoDipendenze')}</p>
          <ul className='list-disc ps-5'>
            {i.dipendenze.map((d) => (
              <li key={d}>{d}</li>
            ))}
          </ul>
        </div>
      )}
    </div>
  )
}

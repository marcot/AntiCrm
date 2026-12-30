import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Pencil, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, erroreDaMostrare } from '@/lib/api'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { ActionEditor, type Action } from '@/features/admin/azioni-record'
import { RuleEditor, type Rule } from '@/features/admin/regole-validazione'
import { useOggetti } from '@/features/oggetti/api'
import { type OggettoOm, useIdOggettiCustom } from './api'

/** Entità standard di un oggetto: 'Azienda' o 'Contatto'. */
const entitaStandard = (oggetto: OggettoOm) =>
  oggetto.name === 'azienda' ? 'Azienda' : 'Contatto'

/**
 * Regole di validazione dell'oggetto. Si creano, modificano ed eliminano dalla scheda sia per gli oggetti custom
 * (ambito: l'oggetto) sia per Azienda e Contatto (ambito: l'entità standard).
 */
export function TabRegole({ oggetto }: { oggetto: OggettoOm }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: objects = [] } = useOggetti()
  const { data: ids = {} } = useIdOggettiCustom()
  const id = (oggetto.tipo === 'custom' || oggetto.sistema) ? ids[oggetto.name] : undefined
  const puoGestire = oggetto.tipo === 'standard' || id !== undefined
  const { data: tutte = [] } = useQuery({
    queryKey: ['validation-rules'],
    queryFn: async () =>
      (await api.get<Rule[]>('/admin/regole-validazione')).data,
  })
  const [editing, setEditing] = useState<Rule | 'new' | null>(null)
  const regole = tutte.filter((r) =>
    oggetto.tipo === 'custom' || oggetto.sistema
      ? r.oggettoCustomId === id
      : r.oggettoCustomId == null && r.entita === entitaStandard(oggetto)
  )

  const elimina = async (r: Rule) => {
    try {
      await api.delete(`/admin/regole-validazione/${r.id}`)
      await qc.invalidateQueries({ queryKey: ['validation-rules'] })
      toast.success(t('objectManager.regolaEliminata'))
    } catch (e) {
      const msg = erroreDaMostrare(e)
      if (msg) toast.error(msg)
    }
  }

  return (
    <div className='grid gap-3'>
      <div className='flex flex-wrap items-center justify-between gap-3'>
        <p className='text-sm text-muted-foreground'>
          {t('objectManager.regoleDesc')}
        </p>
        {puoGestire && (
          <Button size='sm' onClick={() => setEditing('new')}>
            <Plus />
            {t('objectManager.nuovaRegola')}
          </Button>
        )}
      </div>
      <div className='overflow-x-auto rounded-md border'>
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t('objectManager.colNome')}</TableHead>
              <TableHead>{t('objectManager.regolaFormula')}</TableHead>
              <TableHead>{t('objectManager.regolaMessaggio')}</TableHead>
              <TableHead>{t('objectManager.ordine')}</TableHead>
              <TableHead>{t('objectManager.colStato')}</TableHead>
              <TableHead />
            </TableRow>
          </TableHeader>
          <TableBody>
            {regole.map((r) => (
              <TableRow key={r.id}>
                <TableCell className='font-medium'>{r.nome}</TableCell>
                <TableCell className='max-w-72 truncate font-mono text-xs'>
                  {r.espressione}
                </TableCell>
                <TableCell>{r.messaggio}</TableCell>
                <TableCell className='tabular-nums'>{r.ordine}</TableCell>
                <TableCell>
                  {r.attiva ? (
                    <Badge>{t('objectManager.attivo')}</Badge>
                  ) : (
                    <Badge variant='outline'>
                      {t('objectManager.disattivo')}
                    </Badge>
                  )}
                </TableCell>
                <TableCell className='text-end'>
                  {puoGestire && (
                    <>
                      <Button
                        variant='ghost'
                        size='sm'
                        onClick={() => setEditing(r)}
                        aria-label={`${t('objectManager.modifica')} ${r.nome}`}
                      >
                        <Pencil />
                      </Button>
                      <Button
                        variant='ghost'
                        size='sm'
                        onClick={() => void elimina(r)}
                        aria-label={`${t('objectManager.elimina')} ${r.nome}`}
                      >
                        <Trash2 />
                      </Button>
                    </>
                  )}
                </TableCell>
              </TableRow>
            ))}
            {regole.length === 0 && (
              <TableRow>
                <TableCell
                  colSpan={6}
                  className='text-center text-muted-foreground'
                >
                  {t('objectManager.nessunaRegola')}
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </div>
      <p className='text-sm'>
        <Link to='/setup/validation-rules' className='text-primary underline'>
          {t('objectManager.apriRegole')}
        </Link>
      </p>
      {editing && puoGestire && (
        <RuleEditor
          rule={editing === 'new' ? null : editing}
          objects={objects}
          fissaOggettoId={oggetto.tipo === 'custom' ? id : undefined}
          fissaEntita={
            oggetto.tipo === 'standard' ? entitaStandard(oggetto) : undefined
          }
          onClose={() => setEditing(null)}
        />
      )}
    </div>
  )
}

/**
 * Azioni che partono dall'oggetto o arrivano a lui. «In uscita» è un'azione che crea record a partire da questo
 * oggetto; «In arrivo» è un'azione definita su un altro oggetto che crea record di questo.
 */
export function TabAzioni({ oggetto }: { oggetto: OggettoOm }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: objects = [] } = useOggetti()
  const { data: ids = {} } = useIdOggettiCustom()
  const id = (oggetto.tipo === 'custom' || oggetto.sistema) ? ids[oggetto.name] : undefined
  const puoGestire = oggetto.tipo === 'standard' || id !== undefined
  const tipoStandard = oggetto.name === 'azienda' ? 'azienda' : 'contatto'
  const { data: tutte = [] } = useQuery({
    queryKey: ['record-actions'],
    queryFn: async () => (await api.get<Action[]>('/admin/azioni')).data,
  })
  const [editing, setEditing] = useState<Action | 'new' | null>(null)

  const inUscita = (a: Action) =>
    oggetto.tipo === 'custom' || oggetto.sistema
      ? a.sorgenteTipo === 'oggetto' && a.sorgenteOggettoId === id
      : a.sorgenteTipo === tipoStandard
  const inArrivo = (a: Action) =>
    oggetto.tipo === 'custom' || oggetto.sistema
      ? a.destinazioneTipo === 'oggetto' && a.destinazioneOggettoId === id
      : a.destinazioneTipo === tipoStandard
  const azioni = tutte.filter((a) => inUscita(a) || inArrivo(a))

  const elimina = async (a: Action) => {
    try {
      await api.delete(`/admin/azioni/${a.id}`)
      await qc.invalidateQueries({ queryKey: ['record-actions'] })
      toast.success(t('objectManager.azioneEliminata'))
    } catch (e) {
      const msg = erroreDaMostrare(e)
      if (msg) toast.error(msg)
    }
  }

  return (
    <div className='grid gap-3'>
      <div className='flex flex-wrap items-center justify-between gap-3'>
        <p className='text-sm text-muted-foreground'>
          {t('objectManager.azioniDesc')}
        </p>
        {puoGestire && (
          <Button size='sm' onClick={() => setEditing('new')}>
            <Plus />
            {t('objectManager.nuovaAzione')}
          </Button>
        )}
      </div>
      <div className='overflow-x-auto rounded-md border'>
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t('objectManager.azioneEtichetta')}</TableHead>
              <TableHead>{t('objectManager.azioneSorgente')}</TableHead>
              <TableHead>{t('objectManager.azioneDestinazione')}</TableHead>
              <TableHead>{t('objectManager.ordine')}</TableHead>
              <TableHead>{t('objectManager.colStato')}</TableHead>
              <TableHead />
            </TableRow>
          </TableHeader>
          <TableBody>
            {azioni.map((a) => (
              <TableRow key={a.id}>
                <TableCell className='font-medium'>
                  {a.etichetta}{' '}
                  <Badge variant='outline'>
                    {inUscita(a)
                      ? t('objectManager.inUscita')
                      : t('objectManager.inArrivo')}
                  </Badge>
                </TableCell>
                <TableCell>{a.sorgenteNome ?? a.sorgenteTipo}</TableCell>
                <TableCell>
                  {a.destinazioneNome ?? a.destinazioneTipo}
                </TableCell>
                <TableCell className='tabular-nums'>{a.ordine}</TableCell>
                <TableCell>
                  {a.attiva ? (
                    <Badge>{t('objectManager.attivo')}</Badge>
                  ) : (
                    <Badge variant='outline'>
                      {t('objectManager.disattivo')}
                    </Badge>
                  )}
                </TableCell>
                <TableCell className='text-end'>
                  {puoGestire && (
                    <>
                      <Button
                        variant='ghost'
                        size='sm'
                        onClick={() => setEditing(a)}
                        aria-label={`${t('objectManager.modifica')} ${a.etichetta}`}
                      >
                        <Pencil />
                      </Button>
                      <Button
                        variant='ghost'
                        size='sm'
                        onClick={() => void elimina(a)}
                        aria-label={`${t('objectManager.elimina')} ${a.etichetta}`}
                      >
                        <Trash2 />
                      </Button>
                    </>
                  )}
                </TableCell>
              </TableRow>
            ))}
            {azioni.length === 0 && (
              <TableRow>
                <TableCell
                  colSpan={6}
                  className='text-center text-muted-foreground'
                >
                  {t('objectManager.nessunaAzione')}
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </div>
      <p className='text-sm'>
        <Link to='/setup/actions' className='text-primary underline'>
          {t('objectManager.apriAzioni')}
        </Link>
      </p>
      {editing && puoGestire && (
        <ActionEditor
          action={editing === 'new' ? null : editing}
          objects={objects}
          predefinitaSorgente={
            oggetto.tipo === 'custom' ? `oggetto:${id}` : tipoStandard
          }
          onClose={() => setEditing(null)}
        />
      )}
    </div>
  )
}

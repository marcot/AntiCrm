import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { Link2, Pencil, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import {
  api,
  conConfermaDipendenze,
  erroreDaMostrare,
  type CampoCalcolato,
  type CampoCustom,
} from '@/lib/api'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { CampoDialog } from '@/features/admin/campi'
import {
  CampoDialog as CampoCalcolatoDialog,
  useCampiCalcolati,
} from '@/features/admin/campi-calcolati'
import { CampoEditor } from '@/features/admin/oggetti'
import { useCampiCustom } from '@/features/entita/definizioni'
import {
  type Campo,
  type DefRelazione,
  type Oggetto,
  useOggetti,
} from '@/features/oggetti/api'
import { RelazioneEditor } from '@/features/oggetti/relazioni-admin'
import {
  relazioneNuova,
  type CampoOm,
  type OggettoOm,
  useCampiOm,
  useIdOggettiCustom,
} from './api'
import { DialogCampoCore } from './dialog-campo-core'
import { DialogoUsoCampo } from './dialogo-uso-campo'
import { DialogoEliminazione } from './dialogo-eliminazione'

/** Campo nuovo per un oggetto custom: stesso modello che usa la pagina Oggetti custom. */
const campoNuovo = (oggettoId: number): Campo => ({
  id: 0,
  oggettoCustomId: oggettoId,
  name: '',
  etichetta: '',
  tipo: 'Testo',
  opzioni: null,
  sistema: false,
  obbligatorio: false,
  ordine: 100,
  attivo: true,
  visibileInLista: true,
  default: null,
  unico: false,
})

type Modale =
  | { tipo: 'core'; campo: CampoOm }
  | { tipo: 'custom'; campo: CampoCustom | null }
  | { tipo: 'calcolato'; campo: CampoCalcolato | null }
  | { tipo: 'oggetto'; campo: Campo }
  | { tipo: 'elimina'; campo: CampoOm }
  | { tipo: 'relazione'; def: DefRelazione }
  | null

/**
 * Campi dell'oggetto. Ogni riga si modifica con l'editor già usato dalle pagine dedicate: così la
 * scheda dell'Object Manager fa tutto ciò che facevano le tre pagine Setup, che ora reindirizzano qui.
 */
export function TabCampi({ oggetto }: { oggetto: OggettoOm }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: campi = [], isLoading } = useCampiOm(oggetto.name)
  const { data: ids = {} } = useIdOggettiCustom()
  const oggettoId = (oggetto.tipo === 'custom' || oggetto.sistema) ? ids[oggetto.name] : undefined
  const entitaStandard = oggetto.name === 'contatto' ? 'Contatto' : 'Azienda'
  const { data: campiCustom = [] } = useCampiCustom()
  const { data: campiCalcolati = [] } = useCampiCalcolati()
  const { data: oggettiCampi = [] } = useQuery({
    queryKey: ['admin-oggetto-campi', oggettoId],
    enabled: oggettoId !== undefined,
    queryFn: async () =>
      (await api.get<Campo[]>(`/admin/oggetti/${oggettoId}/campi`)).data,
  })
  const { data: objects = [] } = useOggetti()
  const [modale, setModale] = useState<Modale>(null)
  const [usoDi, setUsoDi] = useState<CampoOm | null>(null)
  const [cerca, setCerca] = useState('')

  const cercaNorm = cerca.trim().toLowerCase()
  const tabella = campi
    .filter((c) => c.origine !== 'relazione')
    .filter((c) => !cercaNorm || c.etichetta.toLowerCase().includes(cercaNorm) || c.name.toLowerCase().includes(cercaNorm))

  // Il campo completo che l'editor si aspetta, cercato nella lista della sua entità.
  const trovaCustom = (name: string) =>
    campiCustom.find((c) => c.name === name && c.entita === entitaStandard) ??
    null
  const trovaCalcolato = (name: string) =>
    campiCalcolati.find(
      (c) =>
        c.name === name &&
        (oggetto.tipo === 'custom' || oggetto.sistema
          ? c.oggettoCustomId === oggettoId
          : !c.oggettoCustomId && c.entita === entitaStandard)
    ) ?? null
  const trovaOggettoCampo = (name: string) =>
    oggettiCampi.find((c) => c.name === name && !c.legacy) ?? null

  const eliminaCalcolato = async (c: CampoOm) => {
    const calcolato = trovaCalcolato(c.name)
    if (!calcolato) return
    try {
      await conConfermaDipendenze((params) =>
        api.delete(`/admin/campi-calcolati/${calcolato.id}`, { params })
      )
      await qc.invalidateQueries({ queryKey: ['campi-calcolati'] })
      await qc.invalidateQueries({ queryKey: ['om', 'campi', oggetto.name] })
      toast.success(t('objectManager.campoEliminato'))
    } catch (e) {
      const msg = erroreDaMostrare(e)
      if (msg) toast.error(msg)
    }
  }

  const apriModifica = (c: CampoOm) => {
    if (c.origine === 'core' || c.origine === 'calcolato_sistema')
      return setModale({ tipo: 'core', campo: c })
    if (c.origine === 'calcolato') {
      const calcolato = trovaCalcolato(c.name)
      if (calcolato) setModale({ tipo: 'calcolato', campo: calcolato })
      return
    }
    if (oggetto.tipo === 'custom' || oggetto.sistema) {
      const campo = trovaOggettoCampo(c.name)
      if (campo) setModale({ tipo: 'oggetto', campo })
      return
    }
    setModale({ tipo: 'custom', campo: trovaCustom(c.name) })
  }

  return (
    <div className='grid gap-6'>
      <div className='grid gap-3'>
        <div className='flex flex-wrap items-center justify-between gap-3'>
          <p className='text-sm text-muted-foreground'>
            {t('objectManager.campiDesc')}
          </p>
          <div className='flex flex-wrap gap-2'>
            {oggettoId !== undefined && (
              <Button
                size='sm'
                onClick={() =>
                  setModale({ tipo: 'oggetto', campo: campoNuovo(oggettoId) })
                }
              >
                <Plus />
                {t('objectManager.bottoneNuovoCampo')}
              </Button>
            )}
            {(oggetto.tipo === 'standard' || oggetto.sistema) && (
              <Button
                size='sm'
                onClick={() => setModale({ tipo: 'custom', campo: null })}
              >
                <Plus />
                {t('objectManager.bottoneNuovoCampo')}
              </Button>
            )}
            <Button
              size='sm'
              variant='outline'
              onClick={() => setModale({ tipo: 'calcolato', campo: null })}
            >
              <Plus />
              {t('objectManager.nuovoCalcolato')}
            </Button>
          </div>
        </div>
        <Input
          value={cerca}
          onChange={(e) => setCerca(e.target.value)}
          placeholder={t('objectManager.cercaCampo')}
          aria-label={t('objectManager.cercaCampo')}
          className='max-w-sm'
        />
        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t('objectManager.colEtichetta')}</TableHead>
                <TableHead>{t('objectManager.colDeveloperName')}</TableHead>
                <TableHead>{t('objectManager.colTipo')}</TableHead>
                <TableHead>{t('objectManager.colOrigine')}</TableHead>
                <TableHead>{t('objectManager.colObbligatorio')}</TableHead>
                <TableHead>{t('objectManager.colInLista')}</TableHead>
                <TableHead>{t('objectManager.colStato')}</TableHead>
                <TableHead />
              </TableRow>
            </TableHeader>
            <TableBody>
              {tabella.map((c) => (
                <TableRow key={`${c.origine}-${c.name}`}>
                  <TableCell className='font-medium'>{c.etichetta}</TableCell>
                  <TableCell className='font-mono text-sm'>{c.name}</TableCell>
                  <TableCell>{c.tipo}</TableCell>
                  <TableCell>
                    <Badge variant='outline'>
                      {t(`objectManager.origine.${c.origine}`)}
                    </Badge>
                  </TableCell>
                  <TableCell>
                    {c.obbligatorio
                      ? t('objectManager.si')
                      : t('objectManager.no')}
                  </TableCell>
                  <TableCell>
                    {c.visibileInLista
                      ? t('objectManager.si')
                      : t('objectManager.no')}
                  </TableCell>
                  <TableCell>
                    {c.attivo
                      ? t('objectManager.attivo')
                      : t('objectManager.disattivo')}
                  </TableCell>
                  <TableCell className='text-end'>
                    {(c.modificabile.etichetta || c.origine === 'calcolato_sistema') && (
                      <Button
                        variant='ghost'
                        size='sm'
                        onClick={() => apriModifica(c)}
                        aria-label={`${t('objectManager.modifica')} ${c.etichetta}`}
                      >
                        <Pencil />
                      </Button>
                    )}
                    <Button variant='ghost' size='sm' onClick={() => setUsoDi(c)} aria-label={`${t('objectManager.uso')} ${c.etichetta}`}>
                      <Link2 />
                    </Button>
                    {c.origine === 'calcolato' && (
                      <Button
                        variant='ghost'
                        size='sm'
                        onClick={() => void eliminaCalcolato(c)}
                        aria-label={`${t('objectManager.elimina')} ${c.etichetta}`}
                      >
                        <Trash2 />
                      </Button>
                    )}
                    {(c.origine === 'custom' || c.origine === 'sistema') &&
                      c.eliminabile && (
                        <Button
                          variant='ghost'
                          size='sm'
                          onClick={() =>
                            setModale({ tipo: 'elimina', campo: c })
                          }
                          aria-label={`${t('objectManager.elimina')} ${c.etichetta}`}
                        >
                          <Trash2 />
                        </Button>
                      )}
                    {c.origine === 'sistema' && !c.eliminabile && (
                      <Badge
                        variant='outline'
                        title={c.motivoNonEliminabile ?? undefined}
                      >
                        {t('objectManager.origine.sistema')}
                      </Badge>
                    )}
                  </TableCell>
                </TableRow>
              ))}
              {!isLoading && tabella.length === 0 && (
                <TableRow>
                  <TableCell
                    colSpan={8}
                    className='text-center text-muted-foreground'
                  >
                    {t('objectManager.nessunCampo')}
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </div>
      </div>

      {usoDi && <DialogoUsoCampo oggetto={oggetto} campo={usoDi} onClose={() => setUsoDi(null)} />}
      {modale?.tipo === 'core' && (
        <DialogCampoCore
          oggetto={oggetto}
          campo={modale.campo}
          onClose={() => setModale(null)}
        />
      )}
      {modale?.tipo === 'custom' && (
        <CampoDialog
          campo={modale.campo}
          entitaIniziale={entitaStandard}
          onClose={() => setModale(null)}
        />
      )}
      {modale?.tipo === 'calcolato' && (
        <CampoCalcolatoDialog
          campo={modale.campo}
          onClose={() => setModale(null)}
        />
      )}
      {modale?.tipo === 'oggetto' && (
        <CampoEditor
          key={modale.campo.id}
          field={modale.campo}
          onClose={() => setModale(null)}
          onRelazione={() =>
            setModale({
              tipo: 'relazione',
              def: relazioneNuova(oggetto, oggettoId ?? null),
            })
          }
        />
      )}
      {modale?.tipo === 'elimina' && (
        <DialogoEliminazione
          tipo='campo'
          oggetto={oggetto}
          campo={modale.campo}
          onClose={() => setModale(null)}
          onEliminato={() => setModale(null)}
        />
      )}
      {modale?.tipo === 'relazione' && (
        <RelazioneEditor
          key={modale.def.id}
          def={modale.def}
          objects={objects as Oggetto[]}
          onClose={() => setModale(null)}
          onSaved={() => {
            void qc.invalidateQueries({ queryKey: ['relazioni'] })
            void qc.invalidateQueries({ queryKey: ['schema-relazioni'] })
            void qc.invalidateQueries({
              queryKey: ['om', 'campi', oggetto.name],
            })
          }}
        />
      )}
    </div>
  )
}

import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { Pencil, Plus } from 'lucide-react'
import { Button } from '@/components/ui/button'
import {
  type DefRelazione,
  type Oggetto,
  useOggetti,
  useRelazioni,
} from '@/features/oggetti/api'
import { RelazioneEditor } from '@/features/oggetti/relazioni-admin'
import { relazioneNuova, type OggettoOm, useIdOggettiCustom } from './api'

/**
 * Relazioni che partono dall'oggetto. Ogni relazione si modifica con lo stesso editor della pagina Relazioni
 * di Setup, così la scheda dell'Object Manager ne gestisce tutto il ciclo di vita.
 */
export function TabRelazioni({ oggetto }: { oggetto: OggettoOm }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: ids = {} } = useIdOggettiCustom()
  const oggettoId = (oggetto.tipo === 'custom' || oggetto.sistema) ? ids[oggetto.name] : undefined
  const { data: relazioni = [] } = useRelazioni()
  const { data: objects = [] } = useOggetti()
  const [modale, setModale] = useState<DefRelazione | null>(null)

  const relazioniQui = relazioni.filter((d) =>
    oggetto.tipo === 'custom' || oggetto.sistema
      ? d.sorgenteTipo === 'oggetto' && d.sorgenteOggettoId === oggettoId
      : d.sorgenteTipo === oggetto.name
  )

  return (
    <div className='grid gap-3'>
      <div className='flex flex-wrap items-center justify-between gap-3'>
        <h3 className='font-semibold'>{t('objectManager.relazioni')}</h3>
        <Button
          size='sm'
          variant='outline'
          onClick={() => setModale(relazioneNuova(oggetto, oggettoId ?? null))}
        >
          <Plus />
          {t('objectManager.nuovaRelazione')}
        </Button>
      </div>
      <ul className='grid gap-1 text-sm'>
        {relazioniQui.map((d) => (
          <li
            key={d.id}
            className='flex items-center justify-between gap-3 border-b py-2 last:border-0'
          >
            <span>
              {d.etichetta}{' '}
              <span className='font-mono text-xs text-muted-foreground'>
                ({d.name})
              </span>
            </span>
            <Button
              variant='ghost'
              size='sm'
              onClick={() => setModale(d)}
              aria-label={`${t('objectManager.modifica')} ${d.etichetta}`}
            >
              <Pencil />
            </Button>
          </li>
        ))}
        {relazioniQui.length === 0 && (
          <li className='text-muted-foreground'>
            {t('objectManager.nessunaRelazione')}
          </li>
        )}
      </ul>

      {modale && (
        <RelazioneEditor
          key={modale.id}
          def={modale}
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

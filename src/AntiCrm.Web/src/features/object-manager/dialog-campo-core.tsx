import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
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
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { SelettoreColoreEvidenza } from '@/features/entita/colore-evidenza'
import { type CampoOm, type OggettoOm } from './api'

/**
 * Etichetta, visibilità in lista e valore predefinito di un campo core. Il form riparte dai valori correnti:
 * il componente va montato con una key per campo, così lo stato iniziale è sempre quello del campo aperto.
 */
export function DialogCampoCore({
  oggetto,
  campo,
  onClose,
}: {
  oggetto: OggettoOm
  campo: CampoOm
  onClose: () => void
}) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [etichetta, setEtichetta] = useState(campo.etichetta)
  const [visibile, setVisibile] = useState(campo.visibileInLista)
  const [predefinito, setPredefinito] = useState(campo.default ?? '')
  const [colore, setColore] = useState<string | null>(campo.colore ?? null)
  // Le colonne calcolate di sistema hanno etichetta e visibilità fissate dal codice: qui si sceglie solo il colore.
  const sistema = campo.origine === 'calcolato_sistema'
  // I default dei campi core sono quelli di Azienda e Contatto: l'oggetto standard dà l'entità.
  const entita = oggetto.name === 'contatto' ? 'Contatto' : 'Azienda'
  const puoPredefinito = campo.modificabile.default

  const salva = useMutation({
    mutationFn: async (body: {
      etichetta: string
      visibileInLista: boolean | null
      colore: string | null
    }) => {
      await api.put(
        `/admin/object-manager/oggetti/${oggetto.name}/campi/${campo.name}/core`,
        body
      )
      if (puoPredefinito && predefinito !== (campo.default ?? ''))
        await api.put(`/admin/default-campi/${entita}/${campo.name}`, {
          valore: predefinito || null,
        })
    },
    onSuccess: () => {
      toast.success(t('objectManager.coreSalvato'))
      qc.invalidateQueries({ queryKey: ['om', 'campi', oggetto.name] })
      qc.invalidateQueries({ queryKey: ['default-campi'] })
      qc.invalidateQueries({ queryKey: ['catalogo'] })
      qc.invalidateQueries({ queryKey: ['import', 'target'] })
      onClose()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const opzioni = campo.opzioni ?? []

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className='sm:max-w-lg'>
        <DialogHeader>
          <DialogTitle>
            {t('objectManager.modificaCoreTitolo')}: {campo.name}
          </DialogTitle>
          <DialogDescription>
            {t('objectManager.modificaCoreDesc')}
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-4'>
          {!sistema && (
            <>
          <div className='grid gap-1.5'>
            <Label htmlFor='core-etichetta'>
              {t('objectManager.etichettaCampo')}
            </Label>
            <Input
              id='core-etichetta'
              value={etichetta}
              onChange={(e) => setEtichetta(e.target.value)}
            />
            <span className='text-xs text-muted-foreground'>
              {t('objectManager.etichettaSuggerimento')}
            </span>
          </div>
          <div className='flex items-center gap-2 text-sm'>
            <Switch
              checked={visibile}
              onCheckedChange={setVisibile}
              aria-label={t('objectManager.visibileInListaCampo')}
            />
            <Label>{t('objectManager.visibileInListaCampo')}</Label>
          </div>
            </>
          )}
          <div className='grid gap-1.5'>
            <Label htmlFor='core-colore'>Colore</Label>
            <SelettoreColoreEvidenza id='core-colore' value={colore} onChange={setColore} />
            <span className='text-xs text-muted-foreground'>
              Colora i valori del campo nelle liste. Predefinito = aspetto standard.
            </span>
          </div>
          {puoPredefinito && (
            <div className='grid gap-1.5'>
              <Label htmlFor='core-predefinito'>
                {t('objectManager.valorePredefinito')}
              </Label>
              {campo.tipo === 'Booleano' ? (
                <Select
                  value={predefinito || 'nessuno'}
                  onValueChange={(v) =>
                    setPredefinito(v === 'nessuno' ? '' : v)
                  }
                >
                  <SelectTrigger id='core-predefinito' className='w-52'>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value='nessuno'>
                      {t('objectManager.nessunPredefinito')}
                    </SelectItem>
                    <SelectItem value='true'>{t('objectManager.si')}</SelectItem>
                    <SelectItem value='false'>{t('objectManager.no')}</SelectItem>
                  </SelectContent>
                </Select>
              ) : opzioni.length > 0 ? (
                <Select
                  value={predefinito || 'nessuno'}
                  onValueChange={(v) =>
                    setPredefinito(v === 'nessuno' ? '' : v)
                  }
                >
                  <SelectTrigger id='core-predefinito' className='w-full'>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value='nessuno'>
                      {t('objectManager.nessunPredefinito')}
                    </SelectItem>
                    {opzioni.map((o) => (
                      <SelectItem key={o} value={o}>
                        {o}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              ) : (
                <Input
                  id='core-predefinito'
                  value={predefinito}
                  placeholder={t('objectManager.nessunPredefinito')}
                  onChange={(e) => setPredefinito(e.target.value)}
                />
              )}
              <span className='text-xs text-muted-foreground'>
                {t('objectManager.valorePredefinitoSuggerimento')}
              </span>
            </div>
          )}
        </div>
        <DialogFooter className='gap-2 sm:justify-between'>
          <Button
            variant='ghost'
            disabled={salva.isPending}
            onClick={() =>
              salva.mutate({ etichetta: '', visibileInLista: null, colore: null })
            }
          >
            {t('objectManager.ripristina')}
          </Button>
          <div className='flex gap-2'>
            <Button variant='outline' onClick={onClose}>
              {t('objectManager.annulla')}
            </Button>
            <Button
              disabled={salva.isPending}
              onClick={() =>
                salva.mutate({
                  etichetta: sistema ? '' : etichetta,
                  visibileInLista: sistema ? null : visibile,
                  colore,
                })
              }
            >
              {t('objectManager.salvaCore')}
            </Button>
          </div>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

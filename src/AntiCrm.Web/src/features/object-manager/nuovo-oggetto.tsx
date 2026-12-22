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
import { DEVELOPER_NAME_VALIDO, developerNameDa } from './api'

/** Crea un Oggetto custom. Il Developer Name nasce dal nome singolare e non si cambia dopo. */
export function NuovoOggettoDialog({
  onClose,
  onCreato,
}: {
  onClose: () => void
  onCreato: (name: string) => void
}) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [nome, setNome] = useState('')
  const [plurale, setPlurale] = useState('')
  const [name, setName] = useState('')
  const [nameModificato, setNameModificato] = useState(false)

  const codice = nameModificato ? name : developerNameDa(nome)
  const valido =
    nome.trim() !== '' &&
    plurale.trim() !== '' &&
    DEVELOPER_NAME_VALIDO.test(codice) &&
    codice !== 'azienda' &&
    codice !== 'contatto'

  const crea = useMutation({
    mutationFn: async () =>
      (
        await api.post('/admin/oggetti', {
          name: codice,
          nome: nome.trim(),
          plurale: plurale.trim(),
          attivo: true,
        })
      ).data,
    onSuccess: () => {
      toast.success(t('objectManager.oggettoCreato'))
      qc.invalidateQueries({ queryKey: ['om', 'oggetti'] })
      qc.invalidateQueries({ queryKey: ['admin-oggetti'] })
      qc.invalidateQueries({ queryKey: ['oggetti'] })
      onCreato(codice)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className='sm:max-w-lg'>
        <DialogHeader>
          <DialogTitle>{t('objectManager.nuovoOggetto')}</DialogTitle>
          <DialogDescription>
            {t('objectManager.nuovoOggettoDesc')}
          </DialogDescription>
        </DialogHeader>
        <form
          className='grid gap-4'
          onSubmit={(e) => {
            e.preventDefault()
            if (valido) crea.mutate()
          }}
        >
          <div className='grid gap-1.5'>
            <Label htmlFor='nuovo-oggetto-nome'>
              {t('objectManager.nome')}
            </Label>
            <Input
              id='nuovo-oggetto-nome'
              value={nome}
              onChange={(e) => setNome(e.target.value)}
              required
              autoFocus
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='nuovo-oggetto-plurale'>
              {t('objectManager.plurale')}
            </Label>
            <Input
              id='nuovo-oggetto-plurale'
              value={plurale}
              onChange={(e) => setPlurale(e.target.value)}
              required
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='nuovo-oggetto-name'>
              {t('objectManager.colDeveloperName')}
            </Label>
            <Input
              id='nuovo-oggetto-name'
              className='font-mono'
              value={codice}
              onChange={(e) => {
                setName(e.target.value)
                setNameModificato(true)
              }}
              aria-invalid={
                codice !== '' && !DEVELOPER_NAME_VALIDO.test(codice)
              }
            />
            <span className='text-xs text-muted-foreground'>
              {t('objectManager.nameSuggerimento')}
            </span>
          </div>
          <DialogFooter>
            <Button type='button' variant='outline' onClick={onClose}>
              {t('objectManager.annulla')}
            </Button>
            <Button type='submit' disabled={!valido || crea.isPending}>
              {t('objectManager.creaOggetto')}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

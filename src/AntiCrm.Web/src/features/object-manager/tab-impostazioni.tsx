import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { type OggettoOm } from './api'
import { DialogoEliminazione } from './dialogo-eliminazione'

/** Nome e plurale dell'oggetto. Il Developer Name non si cambia: resta legato ai dati e alle formule. */
export function TabImpostazioni({ oggetto }: { oggetto: OggettoOm }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [nome, setNome] = useState(oggetto.nome)
  const [plurale, setPlurale] = useState(oggetto.plurale)
  const [eliminaAperto, setEliminaAperto] = useState(false)
  const navigate = useNavigate()

  const salva = useMutation({
    mutationFn: async () =>
      api.put(`/admin/object-manager/oggetti/${oggetto.name}`, {
        nome: nome.trim(),
        plurale: plurale.trim(),
      }),
    onSuccess: () => {
      toast.success(t('objectManager.salvato'))
      qc.invalidateQueries({ queryKey: ['om', 'oggetti'] })
      qc.invalidateQueries({ queryKey: ['oggetti'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  if (oggetto.tipo === 'standard' || oggetto.sistema) {
    return (
      <p className='text-sm text-muted-foreground'>
        {t('objectManager.standardNonRinominabile')}
      </p>
    )
  }

  const valido = nome.trim() !== '' && plurale.trim() !== ''
  return (
    <form
      className='grid max-w-xl gap-4'
      onSubmit={(e) => {
        e.preventDefault()
        if (valido) salva.mutate()
      }}
    >
      <div className='grid gap-1.5'>
        <Label htmlFor='om-nome'>{t('objectManager.nome')}</Label>
        <Input
          id='om-nome'
          value={nome}
          onChange={(e) => setNome(e.target.value)}
          required
        />
      </div>
      <div className='grid gap-1.5'>
        <Label htmlFor='om-plurale'>{t('objectManager.plurale')}</Label>
        <Input
          id='om-plurale'
          value={plurale}
          onChange={(e) => setPlurale(e.target.value)}
          required
        />
      </div>
      <div className='grid gap-1.5'>
        <Label>{t('objectManager.colDeveloperName')}</Label>
        <code className='w-fit rounded bg-muted px-2 py-1 text-xs'>
          {oggetto.name}
        </code>
      </div>
      <div>
        <Button type='submit' disabled={!valido || salva.isPending}>
          {t('objectManager.salva')}
        </Button>
      </div>
      <div className='border-t pt-4'>
        <Button
          type='button'
          variant='destructive'
          onClick={() => setEliminaAperto(true)}
        >
          <Trash2 />
          {t('objectManager.eliminaOggetto')}
        </Button>
      </div>
      {eliminaAperto && (
        <DialogoEliminazione
          tipo='oggetto'
          oggetto={oggetto}
          onClose={() => setEliminaAperto(false)}
          onEliminato={() => navigate({ to: '/setup/object-manager' })}
        />
      )}
    </form>
  )
}

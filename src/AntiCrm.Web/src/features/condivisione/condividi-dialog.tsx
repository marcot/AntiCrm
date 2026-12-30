import { useState } from 'react'
import { toast } from 'sonner'
import { useI18n } from '@/i18n/provider'
import { errorMessage } from '@/lib/api'
import { useMe } from '@/stores/auth-store'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import {
  type RigaCondivisione,
  righeDa,
  useAssegnaProprietario,
  useCondivisioni,
  useSalvaCondivisioni,
  useUtentiSelezionabili,
} from './api'
import { EditoreCondivisioni } from './editor'

/** Finestra «Condividi» di un record: chi lo vede e con quali diritti; per l'Admin anche il proprietario. */
export function CondividiDialog({
  open,
  onOpenChange,
  entita,
  base,
  id,
}: {
  open: boolean
  onOpenChange: (aperta: boolean) => void
  entita: 'azienda' | 'oggetto'
  base: string
  id: number
}) {
  const { t } = useI18n()
  const me = useMe()
  const { data, isPending, isError } = useCondivisioni(base, open)
  const { data: utenti = [] } = useUtentiSelezionabili()
  const salva = useSalvaCondivisioni(base)
  const assegna = useAssegnaProprietario()
  // Modifiche in corso: finché l'utente non tocca nulla le righe vengono dal server.
  const [bozza, setBozza] = useState<RigaCondivisione[] | null>(null)
  const [nuovoProprietario, setNuovoProprietario] = useState<string>('')

  const righe = bozza ?? (data ? righeDa(data.condivisioni, t('sharing.everyone')) : [])

  const chiudi = (aperta: boolean) => {
    if (!aperta) setBozza(null)
    onOpenChange(aperta)
  }

  const puoGestire = data?.puoGestire ?? false

  async function onSalva() {
    try {
      await salva.mutateAsync(
        righe.map(({ utenteId, tutti, diritto }) => ({ utenteId, tutti, diritto }))
      )
      toast.success(t('sharing.saved'))
      chiudi(false)
    } catch (e) {
      toast.error(errorMessage(e))
    }
  }

  async function onAssegna() {
    if (!nuovoProprietario) return
    try {
      await assegna.mutateAsync({ entita, id, proprietarioId: nuovoProprietario })
      toast.success(t('sharing.ownerAssigned'))
      setNuovoProprietario('')
    } catch (e) {
      toast.error(errorMessage(e))
    }
  }

  return (
    <Dialog open={open} onOpenChange={chiudi}>
      <DialogContent className='sm:max-w-xl'>
        <DialogHeader>
          <DialogTitle>{t('sharing.title')}</DialogTitle>
          <DialogDescription>
            {isPending
              ? ''
              : isError
                ? errorMessage(null)
                : puoGestire
                  ? t('sharing.hint')
                  : t('sharing.noAccess')}
          </DialogDescription>
        </DialogHeader>

        {data && (
          <div className='grid gap-5'>
            <div className='grid gap-1'>
              <span className='text-xs font-semibold text-muted-foreground'>{t('sharing.owner')}</span>
              <span className='text-sm'>{data.proprietarioNome || '—'}</span>
            </div>

            {me?.isAdmin && (
              <div className='grid gap-2'>
                <span className='text-xs font-semibold text-muted-foreground'>{t('sharing.assignOwner')}</span>
                <div className='flex gap-2'>
                  <Select value={nuovoProprietario} onValueChange={setNuovoProprietario}>
                    <SelectTrigger className='w-full' aria-label={t('sharing.assignOwner')}>
                      <SelectValue placeholder={t('sharing.assignOwner')} />
                    </SelectTrigger>
                    <SelectContent>
                      {utenti.map((u) => (
                        <SelectItem key={u.id} value={u.id}>
                          {u.nome} · {u.email}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  <Button variant='outline' disabled={!nuovoProprietario || assegna.isPending} onClick={onAssegna}>
                    {t('sharing.assign')}
                  </Button>
                </div>
              </div>
            )}

            <EditoreCondivisioni
              righe={righe}
              onChange={setBozza}
              utenti={utenti}
              proprietarioId={data.proprietarioId}
              disabilitato={!puoGestire}
            />
          </div>
        )}

        <DialogFooter>
          <Button variant='outline' onClick={() => chiudi(false)}>
            {t('common.cancel')}
          </Button>
          {puoGestire && (
            <Button onClick={onSalva} disabled={salva.isPending}>
              {t('sharing.save')}
            </Button>
          )}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

import { Trash2, UserPlus } from 'lucide-react'
import { useI18n } from '@/i18n/provider'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import type { Diritto, RigaCondivisione, UtenteSelezionabile } from './api'

/**
 * Editor condiviso da «Condividi» sul record e da «Condividi sempre» nelle impostazioni.
 * Non conosce il server: riceve le righe e le restituisce modificate.
 */
export function EditoreCondivisioni({
  righe,
  onChange,
  utenti,
  proprietarioId,
  disabilitato = false,
}: {
  righe: RigaCondivisione[]
  onChange: (nuove: RigaCondivisione[]) => void
  utenti: UtenteSelezionabile[]
  proprietarioId?: string | null
  disabilitato?: boolean
}) {
  const { t } = useI18n()
  const tutti = righe.find((r) => r.tutti)
  const utentiScelti = righe.filter((r) => !r.tutti)
  const disponibili = utenti.filter(
    (u) => u.id !== proprietarioId && !utentiScelti.some((r) => r.utenteId === u.id)
  )

  const aggiorna = (riga: RigaCondivisione, cambio: Partial<RigaCondivisione>) =>
    onChange(righe.map((r) => (r === riga ? { ...r, ...cambio } : r)))

  return (
    <div className='grid gap-3'>
      <div className='flex items-center justify-between gap-3 rounded-md border border-border px-3 py-2'>
        <div className='flex items-center gap-2'>
          <Switch
            id='condivisione-tutti'
            disabled={disabilitato}
            checked={!!tutti}
            onCheckedChange={(on) =>
              onChange(
                on
                  ? [{ utenteId: null, tutti: true, diritto: 'Modifica', etichetta: t('sharing.everyone') }, ...righe]
                  : righe.filter((r) => !r.tutti)
              )
            }
          />
          <Label htmlFor='condivisione-tutti'>{t('sharing.everyone')}</Label>
        </div>
        {tutti && (
          <DirittoSelect
            valore={tutti.diritto}
            disabilitato={disabilitato}
            onChange={(d) => aggiorna(tutti, { diritto: d })}
          />
        )}
      </div>

      {utentiScelti.map((riga) => (
        <div key={riga.utenteId} className='flex items-center justify-between gap-3 rounded-md border border-border px-3 py-2'>
          <span className='min-w-0 truncate text-sm'>{riga.etichetta}</span>
          <div className='flex items-center gap-2'>
            <DirittoSelect
              valore={riga.diritto}
              disabilitato={disabilitato}
              onChange={(d) => aggiorna(riga, { diritto: d })}
            />
            <Button
              variant='ghost'
              size='icon'
              disabled={disabilitato}
              aria-label={t('sharing.remove')}
              onClick={() => onChange(righe.filter((r) => r !== riga))}
            >
              <Trash2 />
            </Button>
          </div>
        </div>
      ))}

      {!disabilitato && disponibili.length > 0 && (
        <div className='flex items-center gap-2'>
          <UserPlus className='size-4 text-muted-foreground' aria-hidden />
          <Select
            value=''
            onValueChange={(id) => {
              const u = utenti.find((x) => x.id === id)
              if (u) onChange([...righe, { utenteId: u.id, tutti: false, diritto: 'Lettura', etichetta: u.nome }])
            }}
          >
            <SelectTrigger aria-label={t('sharing.add')} className='w-full'>
              <SelectValue placeholder={t('sharing.add')} />
            </SelectTrigger>
            <SelectContent>
              {disponibili.map((u) => (
                <SelectItem key={u.id} value={u.id}>
                  {u.nome} · {u.email}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      )}
    </div>
  )
}

function DirittoSelect({
  valore,
  onChange,
  disabilitato,
}: {
  valore: Diritto
  onChange: (d: Diritto) => void
  disabilitato: boolean
}) {
  const { t } = useI18n()
  return (
    <Select value={valore} onValueChange={(v) => onChange(v as Diritto)} disabled={disabilitato}>
      <SelectTrigger className='w-36' aria-label={t('sharing.right')}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value='Lettura'>{t('sharing.read')}</SelectItem>
        <SelectItem value='Modifica'>{t('sharing.write')}</SelectItem>
      </SelectContent>
    </Select>
  )
}

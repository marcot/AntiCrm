import { useState } from 'react'
import { toast } from 'sonner'
import { useI18n } from '@/i18n/provider'
import { errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import {
  type RigaCondivisione,
  righeDa,
  useCondividiSempre,
  useSalvaCondividiSempre,
  useUtentiSelezionabili,
} from './api'
import { EditoreCondivisioni } from './editor'

/** Form «Condividi sempre» (senza cornice): interruttore, elenco e salvataggio. */
export function CondividiSempreForm() {
  const { t } = useI18n()
  const { data, isPending } = useCondividiSempre()
  const { data: utenti = [] } = useUtentiSelezionabili()
  const salva = useSalvaCondividiSempre()
  // Modifiche in corso: finché l'utente non tocca nulla il valore viene dal server.
  const [bozza, setBozza] = useState<{ attiva: boolean; righe: RigaCondivisione[] } | null>(null)
  const attiva = bozza?.attiva ?? data?.attiva ?? false
  const righe = bozza?.righe ?? (data ? righeDa(data.condivisioni, t('sharing.everyone')) : [])
  const cambia = (cambio: Partial<{ attiva: boolean; righe: RigaCondivisione[] }>) =>
    setBozza({ attiva, righe, ...cambio })

  async function onSalva() {
    try {
      await salva.mutateAsync({
        attiva,
        condivisioni: righe.map(({ utenteId, tutti, diritto }) => ({ utenteId, tutti, diritto })),
      })
      toast.success(t('sharing.saved'))
    } catch (e) {
      toast.error(errorMessage(e))
    }
  }

  if (isPending) return null
  return (
    <div className='grid gap-4'>
      <div className='flex items-center gap-2'>
        <Switch id='condividi-sempre' checked={attiva} onCheckedChange={(v) => cambia({ attiva: v })} />
        <Label htmlFor='condividi-sempre'>{t('sharing.alwaysOn')}</Label>
      </div>
      <EditoreCondivisioni
        righe={righe}
        onChange={(nuove) => cambia({ righe: nuove })}
        utenti={utenti}
        disabilitato={!attiva}
      />
      <div>
        <Button onClick={onSalva} disabled={salva.isPending}>
          {t('sharing.save')}
        </Button>
      </div>
    </div>
  )
}

/** Impostazione personale «Condividi sempre» in una Card autonoma. */
export function CondividiSempre() {
  const { t } = useI18n()
  return (
    <Card>
      <CardHeader>
        <CardTitle>{t('sharing.alwaysTitle')}</CardTitle>
        <p className='text-sm text-muted-foreground'>{t('sharing.alwaysHint')}</p>
      </CardHeader>
      <CardContent className='grid gap-4'>
        <CondividiSempreForm />
      </CardContent>
    </Card>
  )
}

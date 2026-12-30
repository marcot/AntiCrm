import { useState } from 'react'
import { Save } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { ContentSection } from '../components/content-section'
import { Riga, Segreto, useImpostazioniApplicative, useSalvaImpostazioniApplicative } from '../applicazione/condivisi'

export function SettingsEmail() {
  return (
    <ContentSection title='Email' desc='Inviti, recupero password e avvisi: passano da Resend.'>
      <Email />
    </ContentSection>
  )
}

/** Una impostazione per riga. Senza chiave le email finiscono nel log dell'applicazione. */
function Email() {
  const { data } = useImpostazioniApplicative()
  const salva = useSalvaImpostazioniApplicative()
  const [modifiche, setModifiche] = useState<Record<string, string>>({})
  const campo = (chiave: string, dalServer: string | null | undefined) => modifiche[chiave] ?? dalServer ?? ''
  const imposta = (chiave: string, valore: string) => setModifiche((m) => ({ ...m, [chiave]: valore }))
  const o = data?.origine ?? {}

  return (
    <div className='grid gap-4'>
      <Segreto
        id='resend-chiave'
        etichetta='Chiave Resend'
        valore={campo('resendChiave', '')}
        origine={o['postino.resend.chiave']}
        aiuto={`In uso: ${data?.resendChiave ?? 'non impostata'} (senza chiave le email finiscono nel log). Scrivere qui sostituisce il valore; per tornare alla variabile d’ambiente svuotare il campo e salvare.`}
        onChange={(v) => imposta('resendChiave', v)}
      />

      <Riga id='mittente' etichetta='Mittente' origine={o['postino.mittente']} aiuto='Vuoto = anticrm <onboarding@resend.dev>.'>
        <Input
          id='mittente'
          className='max-w-md'
          value={campo('mittente', data?.mittente)}
          onChange={(e) => imposta('mittente', e.target.value)}
          placeholder='anticrm <onboarding@resend.dev>'
        />
      </Riga>

      <div className='flex flex-wrap gap-2'>
        <Button
          onClick={() => salva.mutate({ resendChiave: modifiche.resendChiave ?? null, mittente: campo('mittente', data?.mittente) })}
          disabled={salva.isPending}
        >
          <Save />
          Salva
        </Button>
      </div>
    </div>
  )
}

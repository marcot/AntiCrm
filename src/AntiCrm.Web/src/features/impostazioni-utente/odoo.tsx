import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { PasswordInput } from '@/components/password-input'
import { ContentSection } from '@/features/settings/components/content-section'

type StatoOdooUtente = {
  login: string | null
  chiaveMascherata: string | null
  configurata: boolean
}

/** Sezione «Integrazione Odoo»: login e chiave API personali, usati per cercare le aziende in Odoo. */
export function OdooSection() {
  return (
    <ContentSection
      title='Integrazione Odoo'
      desc='Il tuo login e la tua chiave API Odoo. Con questi AntiCRM cerca le aziende in Odoo e mostra i loro dati, con i tuoi diritti.'
    >
      <CredenzialiOdoo />
    </ContentSection>
  )
}

function CredenzialiOdoo() {
  const qc = useQueryClient()
  const { data } = useQuery({
    queryKey: ['auth', 'odoo'],
    queryFn: async () => (await api.get<StatoOdooUtente>('/auth/odoo')).data,
  })
  const [login, setLogin] = useState('')
  const [chiave, setChiave] = useState('')

  const salva = useMutation({
    mutationFn: async () =>
      api.put('/auth/odoo', { login: login.trim(), chiave: chiave.trim() }),
    onSuccess: () => {
      toast.success('Credenziali Odoo verificate e salvate')
      setChiave('')
      qc.invalidateQueries({ queryKey: ['auth', 'odoo'] })
      qc.invalidateQueries({ queryKey: ['odoo', 'azienda'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const rimuovi = useMutation({
    mutationFn: async () => api.delete('/auth/odoo'),
    onSuccess: () => {
      toast.success('Credenziali Odoo rimosse')
      setLogin('')
      qc.invalidateQueries({ queryKey: ['auth', 'odoo'] })
      qc.invalidateQueries({ queryKey: ['odoo', 'azienda'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <div className='grid max-w-md gap-5'>
      {data && !data.configurata && (
        <Alert variant='destructive'>
          <AlertTriangle />
          <AlertTitle>Odoo non è ancora configurato</AlertTitle>
          <AlertDescription>
            Un amministratore deve impostare l'indirizzo e il database in Setup
            › Odoo.
          </AlertDescription>
        </Alert>
      )}

      <p className='text-sm'>
        Chiave attuale:{' '}
        {data?.chiaveMascherata ? (
          <code>{data.chiaveMascherata}</code>
        ) : (
          <strong>non impostata</strong>
        )}
      </p>

      <div className='grid gap-1.5'>
        <Label htmlFor='odoo-login'>Il tuo login Odoo</Label>
        <Input
          id='odoo-login'
          placeholder={data?.login ?? 'nome@azienda.it'}
          value={login}
          onChange={(e) => setLogin(e.target.value)}
          autoComplete='off'
        />
      </div>

      <div className='grid gap-1.5'>
        <Label htmlFor='odoo-chiave'>La tua chiave API</Label>
        <PasswordInput
          id='odoo-chiave'
          value={chiave}
          onChange={(e) => setChiave(e.target.value)}
          autoComplete='off'
        />
        <p className='text-xs text-muted-foreground'>
          In Odoo: clic sul tuo profilo › Preferenze › Chiavi API › Nuova. Odoo
          mostra la chiave una sola volta: copiala subito.
        </p>
      </div>

      <div className='flex flex-wrap gap-2'>
        <Button
          onClick={() => salva.mutate()}
          disabled={
            !login.trim() ||
            !chiave.trim() ||
            salva.isPending ||
            !data?.configurata
          }
        >
          Verifica e salva
        </Button>
        {data?.login && (
          <Button
            variant='outline'
            onClick={() => rimuovi.mutate()}
            disabled={rimuovi.isPending}
          >
            Rimuovi le credenziali
          </Button>
        )}
      </div>
    </div>
  )
}

import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, Copy, Mail } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { ContentSection } from '../components/content-section'

export interface ConfigOffice365 {
  attiva: boolean
  tenantId: string | null
  clientId: string | null
  segretoImpostato: boolean
  redirectUri: string
  invioDiretto?: boolean
}

export function SettingsOffice365() {
  return (
    <ContentSection
      title='Outlook / Office 365'
      desc='Configura l’app Microsoft dedicata alla creazione di bozze email in Outlook Web. Questa registrazione è separata da quella usata per SharePoint.'
    >
      <Office365 />
    </ContentSection>
  )
}

function Office365() {
  const qc = useQueryClient()
  const [cfg, setCfg] = useState<ConfigOffice365 | null>(null)
  const [tenantId, setTenantId] = useState('')
  const [clientId, setClientId] = useState('')
  const [segreto, setSegreto] = useState('')

  const carica = useQuery({
    queryKey: ['admin', 'email', 'config'],
    queryFn: async () => {
      const r = await api.get<ConfigOffice365>('/admin/email')
      setCfg(r.data)
      setTenantId(r.data.tenantId ?? '')
      setClientId(r.data.clientId ?? '')
      return r.data
    },
  })

  const salva = useMutation({
    mutationFn: async () =>
      api.put('/admin/email', {
        attiva: cfg!.attiva,
        invioDiretto: cfg!.attiva && cfg!.invioDiretto === true,
        tenantId: tenantId.trim(),
        clientId: clientId.trim(),
        segreto: segreto.trim() || null,
      }),
    onSuccess: () => {
      toast.success('Configurazione Outlook salvata')
      setSegreto('')
      qc.invalidateQueries({ queryKey: ['admin', 'email', 'config'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
    onSettled: () => carica.refetch(),
  })

  if (carica.isLoading || cfg === null) return null

  const valida = () => {
    if (!cfg.attiva) return null
    if (!tenantId.trim()) return 'Il Tenant ID è obbligatorio'
    if (!clientId.trim()) return 'Il Client ID è obbligatorio'
    if (!/^[0-9a-fA-F-]{36}$/.test(clientId.trim()))
      return 'Il Client ID deve essere un GUID'
    if (!cfg.segretoImpostato && !segreto.trim())
      return 'Il segreto client è obbligatorio'
    return null
  }

  const err = valida()

  return (
    <Card>
      <CardHeader>
        <CardTitle className='flex items-center gap-2'>
          <Mail className='size-5' />
          <h2>Bozze email Outlook</h2>
          <Badge variant={cfg.attiva ? 'default' : 'outline'}>
            {cfg.attiva ? 'Attiva' : 'Disattiva'}
          </Badge>
        </CardTitle>
        <CardDescription>
          Gli utenti potranno creare bozze nella propria casella Outlook dalla
          scheda Contatto. L’invio diretto, se abilitato, parte solo quando
          l’utente lo conferma.
        </CardDescription>
      </CardHeader>
      <CardContent className='grid gap-4'>
        <div className='flex items-center gap-2 text-sm'>
          <Switch
            checked={cfg.attiva}
            onCheckedChange={(v) =>
              setCfg((c) => (c ? { ...c, attiva: v } : null))
            }
            aria-label='Bozze email Outlook'
          />
          <Label>Attiva le bozze email Outlook</Label>
        </div>

        {cfg.attiva && (
          <div className='grid gap-3'>
            <div className='grid gap-1.5'>
              <Label>
                URI di reindirizzamento da registrare nell’app Entra
              </Label>
              <div className='flex items-center gap-2'>
                <code className='min-w-0 flex-1 rounded bg-muted px-2 py-1 text-xs [overflow-wrap:anywhere]'>
                  {cfg.redirectUri}
                </code>
                <Button
                  type='button'
                  size='icon'
                  variant='outline'
                  aria-label='Copia l’URI di reindirizzamento Outlook'
                  onClick={() =>
                    navigator.clipboard
                      ?.writeText(cfg.redirectUri)
                      .then(() => toast.success('Copiato'))
                  }
                >
                  <Copy />
                </Button>
              </div>
              <p className='text-xs text-muted-foreground'>
                Permessi delegati: Mail.ReadWrite, offline_access e User.Read
                {cfg.invioDiretto ? ', più Mail.Send per l’invio diretto' : ''}.
              </p>
            </div>
            <div className='grid gap-1.5'>
              <div className='flex items-center gap-2 text-sm'>
                <Switch
                  id='outlook-invio'
                  checked={cfg.invioDiretto === true}
                  onCheckedChange={(v) =>
                    setCfg((c) => (c ? { ...c, invioDiretto: v } : null))
                  }
                />
                <Label htmlFor='outlook-invio'>
                  Consenti l’invio diretto delle email
                </Label>
              </div>
              <p className='text-xs text-muted-foreground'>
                Gli utenti potranno inviare subito da Outlook, dalla scheda
                Contatto o in massa sulle aziende. Serve il permesso Mail.Send
                nell’app Entra; chi ha già collegato l’account deve ricollegarlo
                per autorizzare l’invio.
              </p>
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='outlook-tenant'>Tenant ID</Label>
              <Input
                id='outlook-tenant'
                value={tenantId}
                onChange={(e) => setTenantId(e.target.value)}
                placeholder='xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx'
              />
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='outlook-client'>Client ID</Label>
              <Input
                id='outlook-client'
                value={clientId}
                onChange={(e) => setClientId(e.target.value)}
                placeholder='xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx'
              />
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='outlook-secret'>Segreto client</Label>
              <Input
                id='outlook-secret'
                type='password'
                value={segreto}
                onChange={(e) => setSegreto(e.target.value)}
                placeholder={
                  cfg.segretoImpostato
                    ? 'Lascia vuoto per mantenere quello attuale'
                    : 'Valore del segreto client'
                }
                autoComplete='new-password'
              />
              <p className='text-xs text-muted-foreground'>
                Il segreto è cifrato e non viene mai mostrato.
              </p>
            </div>
            {err && (
              <Alert variant='destructive'>
                <AlertTriangle />
                <AlertDescription>{err}</AlertDescription>
              </Alert>
            )}
            <Button
              onClick={() => salva.mutate()}
              disabled={salva.isPending || err !== null}
            >
              Salva configurazione
            </Button>
          </div>
        )}
      </CardContent>
    </Card>
  )
}

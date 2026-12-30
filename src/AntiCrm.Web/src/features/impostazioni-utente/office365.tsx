import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, Check, Loader2, Mail, UserRound } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import { Label } from '@/components/ui/label'
import { Separator } from '@/components/ui/separator'
import { EditorHtmlVisuale } from '@/features/email-templates/editor-html-visuale'
import { ContentSection } from '@/features/settings/components/content-section'

type StatoOffice365 = {
  collegato: boolean
  login: string | null
  firma: string | null
  emailConfigurata: boolean
}

export interface DiagnosiErrore {
  tipo: 'permission' | 'consent' | 'refresh' | 'timeout' | 'generic'
  titolo: string
  messaggi: string[]
}

/** Sezione «Office 365»: login personale, firma e bozze email. */
export function Office365Section() {
  return (
    <ContentSection
      title='Office 365'
      desc='Collega il tuo account Microsoft per creare bozze di email in Outlook Web dalla scheda Contatto, e salva la tua firma HTML.'
    >
      <Office365 />
    </ContentSection>
  )
}

function Office365() {
  const qc = useQueryClient()
  const [firmaModificata, setFirmaModificata] = useState<string | null>(null)
  const [erroreCallback, setErroreCallback] = useState<string | null>(null)

  const { data, isLoading } = useQuery({
    queryKey: ['auth', 'office365'],
    queryFn: async () => (await api.get<StatoOffice365>('/email')).data,
  })

  const firma = firmaModificata ?? data?.firma ?? ''

  const accedi = useMutation({
    mutationFn: async () =>
      (await api.post<{ url: string }>('/email/accedi')).data,
    onSuccess: (r) => {
      window.location.href = r.url
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const scollega = useMutation({
    mutationFn: async () => api.delete('/email/account'),
    onSuccess: () => {
      toast.success('Account Microsoft scollegato')
      qc.invalidateQueries({ queryKey: ['auth', 'office365'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const salvaFirma = useMutation({
    mutationFn: async () =>
      api.put('/email/firma', { firma: firma.trim() || null }),
    onSuccess: () => {
      toast.success('Firma salvata')
      qc.invalidateQueries({ queryKey: ['auth', 'office365'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  // Parsing errore callback + diagnostica
  useEffect(() => {
    const params = new URLSearchParams(window.location.search)
    if (params.has('collegato')) {
      toast.success('Account Microsoft collegato')
      void qc.invalidateQueries({ queryKey: ['auth', 'office365'] })
      window.history.replaceState(null, '', window.location.pathname)
    }
    const errore = params.get('errore')
    if (errore) {
      setErroreCallback(decodeURIComponent(errore))
      window.history.replaceState(null, '', window.location.pathname)
    }
  }, [])

  const diagnostica = useMemo<DiagnosiErrore | null>(() => {
    if (!erroreCallback) return null
    if (
      erroreCallback.includes('access_denied') ||
      erroreCallback.includes('consent_required') ||
      /AADSTS(65004|65001|90094|90008)/.test(erroreCallback)
    ) {
      return {
        tipo: 'consent',
        titolo: 'Consenso non concesso o in attesa di approvazione',
        messaggi: [
          'Microsoft non ha ricevuto il consenso per l’app AntiCRM: l’hai annullato oppure il tenant richiede l’approvazione dell’amministratore.',
          '',
          'Cosa fare:',
          '1. Se la richiesta è in approvazione, attendi che l’amministratore la approvi (Entra → App aziendali → Autorizzazioni → Concedi il consenso amministratore).',
          '2. Dopo l’approvazione, clicca di nuovo “Accedi con Microsoft” e accetta i permessi.',
        ],
      }
    }
    if (
      erroreCallback.includes('Authorization_RequestDenied') ||
      /HTTP 403\b/.test(erroreCallback)
    ) {
      return {
        tipo: 'permission',
        titolo: 'Permesso Microsoft Graph non concesso',
        messaggi: [
          'Microsoft Graph ha rifiutato una chiamata (403): il token non contiene un permesso necessario oppure manca il consenso. I permessi delegati richiesti sono `Mail.ReadWrite`, `User.Read` e `offline_access`.',
          '',
          'Soluzione (da fare una sola volta):',
          '1. Vai su [entra.microsoft.com](https://entra.microsoft.com) → Identità → App registration',
          '2. Seleziona l’app dedicata alle bozze email',
          '3. API permissions → Add a permission → Microsoft Graph → Delegated permissions',
          '4. Verifica che ci siano `Mail.ReadWrite`, `User.Read` e `offline_access`',
          '5. Grant admin consent → Yes',
          '6. Tenta di nuovo la connessione qui sotto',
        ],
      }
    }
    if (
      erroreCallback.includes('token di rinnovo') ||
      erroreCallback.includes('offline_access')
    ) {
      return {
        tipo: 'refresh',
        titolo: 'Microsoft non restituisce un token di rinnovo',
        messaggi: [
          'Il permesso `offline_access` non è concesso nell’app Azure.',
          '',
          'Soluzione:',
          '1. Entra in [entra.microsoft.com](https://entra.microsoft.com) → App registration → la tua app',
          '2. API permissions → Add → Microsoft Graph → Delegated',
          '3. Aggiungi `offline_access`',
          '4. Grant admin consent',
          '5. Riprova qui',
        ],
      }
    }
    if (erroreCallback.includes('scaduta o non è valida')) {
      return {
        tipo: 'timeout',
        titolo: 'Richiesta scaduta',
        messaggi: [
          'La finestra di autenticazione Microsoft è scaduta (max 15 min).',
          '',
          'Riprova cliccando “Accedi con Microsoft” qui sotto.',
        ],
      }
    }
    return {
      tipo: 'generic',
      titolo: 'Errore di accesso',
      messaggi: [erroreCallback],
    }
  }, [erroreCallback])

  if (isLoading || !data)
    return <p className='text-sm text-muted-foreground'>Caricamento…</p>

  return (
    <div className='grid gap-4'>
      {/* Connessione */}
      <Card>
        <CardHeader>
          <CardTitle className='flex items-center gap-2'>
            <UserRound className='size-5' />
            <h2>Connessione Microsoft</h2>
          </CardTitle>
          <CardDescription>
            Collega il tuo account Microsoft per creare bozze di email in
            Outlook dalla scheda Contatto.
          </CardDescription>
        </CardHeader>
        <CardContent className='grid gap-3'>
          {/* Diagnosi errore */}
          {diagnostica && (
            <Alert variant='destructive'>
              <AlertTriangle />
              <AlertTitle>{diagnostica.titolo}</AlertTitle>
              <AlertDescription className='mt-2 space-y-2'>
                <code className='block rounded bg-muted px-2 py-1 text-xs [overflow-wrap:anywhere]'>
                  {erroreCallback}
                </code>
                {diagnostica.tipo !== 'generic' &&
                  diagnostica.messaggi.map((m, i) =>
                    m === '' ? (
                      <br key={i} />
                    ) : (
                      <p key={i} className='text-sm leading-relaxed'>
                        {m}
                      </p>
                    )
                  )}
              </AlertDescription>
            </Alert>
          )}
          {data.collegato ? (
            <div className='grid gap-3'>
              <p className='flex items-center gap-2 text-sm'>
                <UserRound className='size-4 text-primary' aria-hidden />
                Collegato come <strong>{data.login}</strong>
              </p>
              <Button
                variant='outline'
                onClick={() => scollega.mutate()}
                disabled={scollega.isPending}
              >
                Scollega
              </Button>
            </div>
          ) : (
            <Button
              onClick={() => accedi.mutate()}
              disabled={accedi.isPending || !data.emailConfigurata}
            >
              {accedi.isPending ? (
                <Loader2 className='animate-spin' />
              ) : (
                <UserRound />
              )}
              Accedi con Microsoft
            </Button>
          )}
          {!data.emailConfigurata && (
            <p className='text-xs text-muted-foreground'>
              L'amministratore deve attivare Office 365 in Setup › Outlook /
              Office 365 prima di collegare il tuo account.
            </p>
          )}
        </CardContent>
      </Card>

      <Separator />

      {/* Firma */}
      <Card>
        <CardHeader>
          <CardTitle className='flex items-center gap-2'>
            <Mail className='size-5' />
            <h2>Firma email</h2>
          </CardTitle>
          <CardDescription>
            Questa firma viene aggiunta automaticamente alle bozze di email
            create da AntiCRM.
          </CardDescription>
        </CardHeader>
        <CardContent className='grid gap-3'>
          <div className='grid gap-1.5'>
            <Label htmlFor='firma-365'>Firma</Label>
            <EditorHtmlVisuale
              id='firma-365'
              value={firma}
              onChange={setFirmaModificata}
              placeholder='Grazie, Nome Cognome'
            />
            <p className='text-xs text-muted-foreground'>
              Modifica la firma in modalità Visuale oppure incolla il tuo HTML.
              Limite: 10000 caratteri ({firma.length}/10000).
            </p>
          </div>
          <Button
            onClick={() => salvaFirma.mutate()}
            disabled={salvaFirma.isPending || firma.length > 10000}
          >
            {salvaFirma.isPending ? (
              <Loader2 className='animate-spin' />
            ) : (
              <Check />
            )}
            Salva firma
          </Button>
        </CardContent>
      </Card>
    </div>
  )
}

import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { ContentSection } from '../components/content-section'

type StatoAdmin = { connected: boolean; qr: string | null }
type Collegamento = {
  userId: string
  nome: string
  email: string
  attivo: boolean
  sender: string
  pinImpostato: boolean
  pinBloccatoFino: string | null
}

/** Gestione del numero WhatsApp del servizio: uno solo per tutto AntiCrm, riservato agli amministratori. */
export function SettingsWhatsApp() {
  const qc = useQueryClient()
  const stato = useQuery({
    queryKey: ['whatsapp', 'admin'],
    queryFn: async () =>
      (await api.get<StatoAdmin>('/admin/whatsapp/status')).data,
    refetchInterval: 10000,
  })
  const [daRevocare, setDaRevocare] = useState<Collegamento | null>(null)
  const collegamenti = useQuery({
    queryKey: ['whatsapp', 'links'],
    queryFn: async () =>
      (await api.get<Collegamento[]>('/admin/whatsapp/links')).data,
    refetchInterval: 30000,
  })
  const revoca = useMutation({
    mutationFn: async (userId: string) =>
      api.delete(`/admin/whatsapp/links/${userId}`),
    onSuccess: () => {
      toast.success('Collegamento revocato')
      setDaRevocare(null)
      void qc.invalidateQueries({ queryKey: ['whatsapp'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const logout = useMutation({
    mutationFn: async () => api.post('/admin/whatsapp/logout'),
    onSuccess: () => {
      toast.success(
        'Numero del servizio scollegato: tutti i collegamenti degli utenti sono stati revocati'
      )
      void qc.invalidateQueries({ queryKey: ['whatsapp'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <ContentSection
      title='WhatsApp'
      desc='Il numero dedicato all’assistente AntiCrm. È uno solo per tutta l’installazione e lo gestiscono solo gli amministratori.'
    >
      <div className='space-y-4'>
        <Card>
          <CardHeader>
            <CardTitle>Numero del servizio</CardTitle>
            <CardDescription>
              Scansiona il QR dall’app WhatsApp del numero dedicato:
              Impostazioni → Dispositivi collegati → Collega un dispositivo. Chi
              lo scansiona diventa il dispositivo collegato al numero.
            </CardDescription>
          </CardHeader>
          <CardContent className='space-y-3'>
            <p>
              {stato.data?.connected ? 'Connesso' : 'In attesa di collegamento'}
            </p>
            {stato.data?.qr && (
              <img
                alt='QR di collegamento WhatsApp del servizio'
                src={stato.data.qr}
                className='h-60 w-60'
              />
            )}
            {!stato.data?.connected && !stato.data?.qr && (
              <p className='text-sm text-muted-foreground'>
                Il QR compare quando il servizio whatsapp-baileys è avviato. Se
                non compare, controlla che sia in esecuzione e che i segreti
                configurati siano gli stessi su AntiCrm e sul servizio.
              </p>
            )}
            <Button
              variant='outline'
              onClick={() => logout.mutate()}
              disabled={logout.isPending}
            >
              Scollega il numero del servizio
            </Button>
            <p className='text-sm text-muted-foreground'>
              Scollegare il numero revoca anche i collegamenti di tutti gli
              utenti: dovranno generare un nuovo codice.
            </p>
          </CardContent>
        </Card>
        <Card>
          <CardHeader>
            <CardTitle>Utenti collegati</CardTitle>
            <CardDescription>
              I numeri che possono usare l’assistente su WhatsApp. Revoca un
              collegamento se un telefono è stato perso o l’utente non deve più
              usare il canale: potrà generare un nuovo codice dalle sue
              impostazioni.
            </CardDescription>
          </CardHeader>
          <CardContent>
            {collegamenti.isLoading ? (
              <p className='text-sm text-muted-foreground'>Caricamento…</p>
            ) : (collegamenti.data ?? []).length === 0 ? (
              <p className='text-sm text-muted-foreground'>
                Nessun utente collegato.
              </p>
            ) : (
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead>Utente</TableHead>
                    <TableHead>Email</TableHead>
                    <TableHead>Numero</TableHead>
                    <TableHead>Stato</TableHead>
                    <TableHead />
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {(collegamenti.data ?? []).map((c) => (
                    <TableRow key={c.userId}>
                      <TableCell>{c.nome}</TableCell>
                      <TableCell>{c.email}</TableCell>
                      <TableCell className='font-mono text-xs'>
                        {c.sender.split('@')[0]}
                      </TableCell>
                      <TableCell className='flex flex-wrap gap-1'>
                        {!c.attivo && (
                          <Badge variant='outline'>Utente disattivato</Badge>
                        )}
                        {!c.pinImpostato && (
                          <Badge variant='secondary'>PIN non impostato</Badge>
                        )}
                        {c.pinBloccatoFino && (
                          <Badge variant='destructive'>
                            PIN bloccato fino alle{' '}
                            {new Date(c.pinBloccatoFino).toLocaleTimeString()}
                          </Badge>
                        )}
                        {c.attivo && c.pinImpostato && !c.pinBloccatoFino && (
                          <Badge variant='outline'>Attivo</Badge>
                        )}
                      </TableCell>
                      <TableCell className='text-right'>
                        <Button
                          variant='outline'
                          size='sm'
                          onClick={() => setDaRevocare(c)}
                        >
                          Revoca
                        </Button>
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            )}
          </CardContent>
        </Card>
        <ConfirmDialog
          open={daRevocare !== null}
          onOpenChange={(aperto) => !aperto && setDaRevocare(null)}
          title={`Revocare il collegamento di ${daRevocare?.nome ?? ''}?`}
          desc='Da quel momento il numero non potrà più usare l’assistente su WhatsApp. L’utente potrà collegarsi di nuovo generando un nuovo codice.'
          confirmText='Revoca'
          destructive
          isLoading={revoca.isPending}
          handleConfirm={() => daRevocare && revoca.mutate(daRevocare.userId)}
        />
      </div>
    </ContentSection>
  )
}

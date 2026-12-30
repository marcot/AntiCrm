import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { ContentSection } from '@/features/settings/components/content-section'
import { useMe } from '@/stores/auth-store'

type Stato = { connected: boolean; sender: string | null }
type Collegamento = { code: string; expiresAt: string }

export function WhatsAppSection() {
  const qc = useQueryClient()
  const [collegamento, setCollegamento] = useState<Collegamento | null>(null)
  const [pin, setPin] = useState('')
  const me = useMe()
  const stato = useQuery({ queryKey: ['whatsapp', 'status'], queryFn: async () => (await api.get<Stato>('/whatsapp/status')).data, refetchInterval: 10000 })
  const genera = useMutation({ mutationFn: async () => (await api.post<Collegamento>('/whatsapp/link')).data, onSuccess: setCollegamento, onError: (e) => toast.error(errorMessage(e)) })
  const revoca = useMutation({ mutationFn: async () => api.delete('/whatsapp/link'), onSuccess: () => { setCollegamento(null); void qc.invalidateQueries({ queryKey: ['whatsapp', 'status'] }) }, onError: (e) => toast.error(errorMessage(e)) })
  const salvaPin = useMutation({ mutationFn: async () => api.put('/whatsapp/pin', { pin }), onSuccess: () => { setPin(''); toast.success('PIN salvato') }, onError: (e) => toast.error(errorMessage(e)) })

  return <ContentSection title='WhatsApp' desc='Collega il tuo numero all’assistente AntiCrm e usa i tuoi permessi anche in chat.'>
    <div className='space-y-4'>
      {me?.isAdmin && <p className='text-sm text-muted-foreground'>Il numero del servizio e il suo QR si gestiscono in <Link to='/setup/whatsapp' className='underline'>Setup › WhatsApp</Link>.</p>}
      <Card><CardHeader><CardTitle>Il tuo numero</CardTitle><CardDescription>Genera un codice e invialo dal tuo WhatsApp al numero del servizio. Il codice si usa una sola volta.</CardDescription></CardHeader><CardContent className='space-y-3'><p>{stato.data?.connected ? `Numero collegato: ${stato.data.sender ?? ''}` : 'Nessun numero collegato'}</p>{collegamento && <p>Codice: <strong>{collegamento.code}</strong> · Scade: {new Date(collegamento.expiresAt).toLocaleString()}</p>}<div className='flex gap-2'><Button onClick={() => genera.mutate()} disabled={genera.isPending}>Genera codice</Button><Button variant='outline' onClick={() => revoca.mutate()} disabled={!stato.data?.connected || revoca.isPending}>Revoca collegamento</Button></div></CardContent></Card>
      <Card><CardHeader><CardTitle>PIN di conferma</CardTitle><CardDescription>Il PIN serve per confermare le proposte in chat. Il messaggio che contiene il PIN può restare nella cronologia WhatsApp.</CardDescription></CardHeader><CardContent className='flex gap-2'><Input type='password' inputMode='numeric' value={pin} onChange={(e) => setPin(e.target.value)} placeholder='Nuovo PIN' aria-label='Nuovo PIN WhatsApp' /><Button onClick={() => salvaPin.mutate()} disabled={!pin || salvaPin.isPending}>Salva PIN</Button></CardContent></Card>
    </div>
  </ContentSection>
}

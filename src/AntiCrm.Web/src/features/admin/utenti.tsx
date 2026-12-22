import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { Eye, MailPlus, Pencil, UserPlus } from 'lucide-react'
import { toast } from 'sonner'
import { useImpersonazione, useMe } from '@/stores/auth-store'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

type Utente = {
  id: string
  email: string
  nome: string
  ruolo: 'Admin' | 'User'
  attivo: boolean
  passwordImpostata: boolean
  bloccatoFino: string | null
}

export function UtentiPage() {
  const qc = useQueryClient()
  const me = useMe()
  const { t } = useI18n()
  const { data = [] } = useQuery({
    queryKey: ['users'],
    queryFn: async () => (await api.get<Utente[]>('/users')).data,
  })
  const [edit, setEdit] = useState<Utente | 'nuovo' | null>(null)
  const [daImpersonare, setDaImpersonare] = useState<Utente | null>(null)
  const [avvioImpersonazione, setAvvioImpersonazione] = useState(false)
  const { avvia } = useImpersonazione()
  const invito = useMutation({
    mutationFn: async (id: string) => api.post(`/users/${id}/invito`),
    onSuccess: () => toast.success(t('users.emailSent')),
  })
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle title={t('nav.users')} desc={t('users.description')}>
          <Button onClick={() => setEdit('nuovo')}>
            <UserPlus />
            {t('users.new')}
          </Button>
        </PageTitle>
        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead scope='col'>{t('common.name')}</TableHead>
                <TableHead scope='col'>{t('auth.email')}</TableHead>
                <TableHead scope='col'>{t('users.role')}</TableHead>
                <TableHead scope='col'>{t('users.status')}</TableHead>
                <TableHead scope='col'>
                  <span className='sr-only'>{t('common.actions')}</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {data.map((u) => (
                <TableRow key={u.id}>
                  <TableCell className='font-medium'>
                    {u.nome || '—'}
                    {u.id === me?.id && (
                      <span className='text-muted-foreground'>
                        {' '}
                        ({t('users.you')})
                      </span>
                    )}
                  </TableCell>
                  <TableCell>{u.email}</TableCell>
                  <TableCell>
                    {u.ruolo === 'Admin' ? t('users.admin') : t('users.user')}
                  </TableCell>
                  <TableCell className='flex flex-wrap gap-1'>
                    {!u.attivo && (
                      <Badge variant='outline'>{t('users.disabled')}</Badge>
                    )}
                    {u.attivo && !u.passwordImpostata && (
                      <Badge variant='secondary'>
                        {t('users.invitePending')}
                      </Badge>
                    )}
                    {u.bloccatoFino && (
                      <Badge variant='destructive'>
                        {t('users.lockedUntil', {
                          date: formatDataOra(u.bloccatoFino),
                        })}
                      </Badge>
                    )}
                    {u.attivo && u.passwordImpostata && !u.bloccatoFino && (
                      <Badge variant='outline'>{t('users.active')}</Badge>
                    )}
                  </TableCell>
                  <TableCell className='text-end whitespace-nowrap'>
                    <Button
                      variant='ghost'
                      size='sm'
                      onClick={() => invito.mutate(u.id)}
                      disabled={!u.attivo}
                    >
                      <MailPlus />
                      {u.passwordImpostata
                        ? t('users.sendReset')
                        : t('users.resendInvite')}
                    </Button>
                    {u.attivo && u.passwordImpostata && u.id !== me?.id && u.ruolo !== 'Admin' && (
                      <Button
                        variant='ghost'
                        size='sm'
                        onClick={() => setDaImpersonare(u)}
                        aria-label={`${t('impersonation.start')} ${u.email}`}
                      >
                        <Eye />
                        {t('impersonation.start')}
                      </Button>
                    )}
                    <Button
                      variant='ghost'
                      size='sm'
                      onClick={() => setEdit(u)}
                      aria-label={`${t('common.edit')} ${u.email}`}
                    >
                      <Pencil />
                    </Button>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
      </Main>
      <ConfirmDialog
        open={daImpersonare !== null}
        onOpenChange={(aperto) => !aperto && setDaImpersonare(null)}
        title={t('impersonation.confirmTitle', { nome: daImpersonare?.nome ?? '' })}
        desc={t('impersonation.confirmDesc', { nome: daImpersonare?.nome ?? '' })}
        confirmText={t('impersonation.confirm')}
        isLoading={avvioImpersonazione}
        handleConfirm={async () => {
          if (!daImpersonare) return
          setAvvioImpersonazione(true)
          try {
            await avvia(daImpersonare.id)
          } catch (e) {
            toast.error(errorMessage(e))
          } finally {
            setAvvioImpersonazione(false)
          }
        }}
      />
      {edit && (
        <UtenteDialog
          utente={edit === 'nuovo' ? null : edit}
          onClose={() => setEdit(null)}
          onSaved={() => {
            qc.invalidateQueries({ queryKey: ['users'] })
            setEdit(null)
          }}
        />
      )}
    </>
  )
}

function UtenteDialog({
  utente,
  onClose,
  onSaved,
}: {
  utente: Utente | null
  onClose: () => void
  onSaved: () => void
}) {
  const { t } = useI18n()
  const [email, setEmail] = useState(utente?.email ?? '')
  const [nome, setNome] = useState(utente?.nome ?? '')
  const [ruolo, setRuolo] = useState<string>(utente?.ruolo ?? 'User')
  const [attivo, setAttivo] = useState(utente?.attivo ?? true)
  const [errore, setErrore] = useState<string | null>(null)
  const m = useMutation({
    mutationFn: async () =>
      utente
        ? api.put(`/users/${utente.id}`, { nome, ruolo, attivo })
        : api.post('/users', { email, nome, ruolo }),
    onSuccess: () => {
      toast.success(utente ? t('users.updated') : t('users.created'))
      onSaved()
    },
    onError: (e) => setErrore(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className='sm:max-w-md'>
        <form
          className='grid gap-4'
          onSubmit={(e) => {
            e.preventDefault()
            setErrore(null)
            m.mutate()
          }}
        >
          <DialogHeader>
            <DialogTitle>
              {utente ? t('users.edit') : t('users.new')}
            </DialogTitle>
            <DialogDescription>
              {utente ? utente.email : t('users.inviteDescription')}
            </DialogDescription>
          </DialogHeader>
          {errore && (
            <p role='alert' className='text-sm text-destructive'>
              {errore}
            </p>
          )}
          {!utente && (
            <div className='grid gap-1.5'>
              <Label htmlFor='utente-email'>{t('auth.email')}</Label>
              <Input
                id='utente-email'
                type='email'
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                required
                autoFocus
              />
            </div>
          )}
          <div className='grid gap-1.5'>
            <Label htmlFor='utente-nome'>{t('common.name')}</Label>
            <Input
              id='utente-nome'
              value={nome}
              onChange={(e) => setNome(e.target.value)}
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='utente-ruolo'>{t('users.role')}</Label>
            <Select value={ruolo} onValueChange={setRuolo}>
              <SelectTrigger id='utente-ruolo' className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='User'>{t('users.user')}</SelectItem>
                <SelectItem value='Admin'>{t('users.admin')}</SelectItem>
              </SelectContent>
            </Select>
          </div>
          {utente && (
            <label className='flex items-center gap-2'>
              <Switch checked={attivo} onCheckedChange={setAttivo} />
              {t('users.accountActive')}
            </label>
          )}
          <DialogFooter>
            <Button type='button' variant='ghost' onClick={onClose}>
              {t('common.cancel')}
            </Button>
            <Button type='submit' disabled={m.isPending}>
              {t('common.save')}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

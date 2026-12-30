import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Copy, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { useI18n } from '@/i18n/provider'
import { api, errorMessage } from '@/lib/api'
import { useUtentiSelezionabili } from '@/features/condivisione/api'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

type ChiaveApi = {
  id: number
  nome: string
  utenteId: string
  utenteEmail: string
  soloLettura: boolean
  attiva: boolean
  prefisso: string
  createdAt: string
  ultimoUso: string | null
  disattivataIl: string | null
}

const chiaviKey = ['chiavi-api'] as const

/** Setup › Chiavi API: chiavi per servizi esterni, collegate a un utente, con sola lettura o disattivazione. */
export function ChiaviApiPage() {
  const { t, locale } = useI18n()
  const qc = useQueryClient()
  const { data: chiavi = [] } = useQuery({
    queryKey: chiaviKey,
    queryFn: async () => (await api.get<ChiaveApi[]>('/admin/chiavi-api')).data,
  })
  const [nuova, setNuova] = useState(false)
  const [tokenCreato, setTokenCreato] = useState<string | null>(null)

  const cambiaStato = useMutation({
    mutationFn: async (vars: { id: number; attiva: boolean }) =>
      api.put(`/admin/chiavi-api/${vars.id}`, { attiva: vars.attiva }),
    onSuccess: () => qc.invalidateQueries({ queryKey: chiaviKey }),
    onError: (e) => toast.error(errorMessage(e)),
  })

  const elimina = useMutation({
    mutationFn: async (id: number) => api.delete(`/admin/chiavi-api/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: chiaviKey }),
    onError: (e) => toast.error(errorMessage(e)),
  })

  const data = (iso: string | null) => (iso ? new Date(iso).toLocaleString(locale) : t('apiKeys.never'))

  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle title={t('apiKeys.title')} desc={t('apiKeys.desc')}>
          <Button onClick={() => setNuova(true)}>
            <Plus />
            {t('apiKeys.new')}
          </Button>
        </PageTitle>

        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t('apiKeys.name')}</TableHead>
                <TableHead>{t('apiKeys.user')}</TableHead>
                <TableHead>{t('apiKeys.prefix')}</TableHead>
                <TableHead>{t('apiKeys.mode')}</TableHead>
                <TableHead>{t('apiKeys.lastUsed')}</TableHead>
                <TableHead>{t('apiKeys.active')}</TableHead>
                <TableHead className='w-12' />
              </TableRow>
            </TableHeader>
            <TableBody>
              {chiavi.length === 0 && (
                <TableRow>
                  <TableCell colSpan={7} className='text-center text-muted-foreground'>
                    {t('apiKeys.empty')}
                  </TableCell>
                </TableRow>
              )}
              {chiavi.map((c) => (
                <TableRow key={c.id}>
                  <TableCell className='font-medium'>{c.nome}</TableCell>
                  <TableCell>{c.utenteEmail}</TableCell>
                  <TableCell className='font-mono text-xs'>ak_{c.prefisso}_…</TableCell>
                  <TableCell>{c.soloLettura ? t('apiKeys.readOnly') : t('apiKeys.readWrite')}</TableCell>
                  <TableCell>{data(c.ultimoUso)}</TableCell>
                  <TableCell>
                    <Switch
                      checked={c.attiva}
                      aria-label={t('apiKeys.active')}
                      onCheckedChange={(on) => cambiaStato.mutate({ id: c.id, attiva: on })}
                    />
                  </TableCell>
                  <TableCell>
                    <Button
                      variant='ghost'
                      size='icon'
                      aria-label={t('apiKeys.delete')}
                      onClick={() => {
                        if (window.confirm(t('apiKeys.deleteConfirm'))) elimina.mutate(c.id)
                      }}
                    >
                      <Trash2 />
                    </Button>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
      </Main>

      <NuovaChiaveDialog
        open={nuova}
        onOpenChange={setNuova}
        onCreata={(token) => {
          setNuova(false)
          setTokenCreato(token)
          qc.invalidateQueries({ queryKey: chiaviKey })
        }}
      />

      <Dialog open={tokenCreato !== null} onOpenChange={(a) => !a && setTokenCreato(null)}>
        <DialogContent className='sm:max-w-lg'>
          <DialogHeader>
            <DialogTitle>{t('apiKeys.createdTitle')}</DialogTitle>
            <DialogDescription>{t('apiKeys.createdHint')}</DialogDescription>
          </DialogHeader>
          <div className='flex gap-2'>
            <Input readOnly value={tokenCreato ?? ''} className='font-mono text-xs' aria-label={t('apiKeys.token')} />
            <Button
              variant='outline'
              onClick={async () => {
                await navigator.clipboard.writeText(tokenCreato ?? '')
                toast.success(t('apiKeys.copied'))
              }}
            >
              <Copy />
              {t('apiKeys.copy')}
            </Button>
          </div>
          <DialogFooter>
            <Button onClick={() => setTokenCreato(null)}>{t('apiKeys.done')}</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}

function NuovaChiaveDialog({
  open,
  onOpenChange,
  onCreata,
}: {
  open: boolean
  onOpenChange: (a: boolean) => void
  onCreata: (token: string) => void
}) {
  const { t } = useI18n()
  const { data: utenti = [] } = useUtentiSelezionabili()
  const [nome, setNome] = useState('')
  const [utenteId, setUtenteId] = useState('')
  const [soloLettura, setSoloLettura] = useState(false)

  const crea = useMutation({
    mutationFn: async () =>
      (await api.post<{ token: string }>('/admin/chiavi-api', { nome, utenteId, soloLettura })).data,
    onSuccess: ({ token }) => {
      setNome('')
      setUtenteId('')
      setSoloLettura(false)
      onCreata(token)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className='sm:max-w-md'>
        <DialogHeader>
          <DialogTitle>{t('apiKeys.new')}</DialogTitle>
          <DialogDescription>{t('apiKeys.newHint')}</DialogDescription>
        </DialogHeader>
        <div className='grid gap-4'>
          <div className='grid gap-2'>
            <Label htmlFor='chiave-nome'>{t('apiKeys.name')}</Label>
            <Input id='chiave-nome' value={nome} maxLength={80} onChange={(e) => setNome(e.target.value)} />
          </div>
          <div className='grid gap-2'>
            <Label>{t('apiKeys.user')}</Label>
            <Select value={utenteId} onValueChange={setUtenteId}>
              <SelectTrigger aria-label={t('apiKeys.user')}>
                <SelectValue placeholder={t('apiKeys.userHint')} />
              </SelectTrigger>
              <SelectContent>
                {utenti.map((u) => (
                  <SelectItem key={u.id} value={u.id}>
                    {u.nome} · {u.email}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <div className='flex items-center gap-2'>
            <Switch id='chiave-sola-lettura' checked={soloLettura} onCheckedChange={setSoloLettura} />
            <Label htmlFor='chiave-sola-lettura'>{t('apiKeys.readOnly')}</Label>
          </div>
        </div>
        <DialogFooter>
          <Button variant='outline' onClick={() => onOpenChange(false)}>
            {t('common.cancel')}
          </Button>
          <Button onClick={() => crea.mutate()} disabled={!nome.trim() || !utenteId || crea.isPending}>
            {t('apiKeys.create')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

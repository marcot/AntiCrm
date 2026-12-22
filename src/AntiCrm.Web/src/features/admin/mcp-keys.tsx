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

type McpKey = {
  id: number
  nome: string
  utenteId: string
  utenteEmail: string
  soloLettura: boolean
  attiva: boolean
  prefisso: string
  createdAt: string
  scadeIl: string | null
  ultimoUso: string | null
}

const key = ['chiavi-mcp'] as const

/** Setup › Server MCP: credenziali remote dedicate, revocabili e mostrate una sola volta. */
export function McpKeysPage() {
  const { t, locale } = useI18n()
  const qc = useQueryClient()
  const { data: keys = [] } = useQuery({ queryKey: key, queryFn: async () => (await api.get<McpKey[]>('/admin/chiavi-mcp')).data })
  const [newOpen, setNewOpen] = useState(false)
  const [created, setCreated] = useState<string | null>(null)
  const toggle = useMutation({
    mutationFn: async (v: { id: number; active: boolean }) => api.put(`/admin/chiavi-mcp/${v.id}`, { attiva: v.active }),
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
    onError: (e) => toast.error(errorMessage(e)),
  })
  const remove = useMutation({
    mutationFn: async (id: number) => api.delete(`/admin/chiavi-mcp/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
    onError: (e) => toast.error(errorMessage(e)),
  })
  const date = (value: string | null) => (value ? new Date(value).toLocaleString(locale) : t('mcpKeys.never'))
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle title={t('mcpKeys.title')} desc={t('mcpKeys.desc')}>
          <Button onClick={() => setNewOpen(true)}><Plus />{t('mcpKeys.new')}</Button>
        </PageTitle>
        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader><TableRow>
              <TableHead>{t('mcpKeys.name')}</TableHead><TableHead>{t('mcpKeys.user')}</TableHead>
              <TableHead>{t('mcpKeys.prefix')}</TableHead><TableHead>{t('mcpKeys.mode')}</TableHead>
              <TableHead>{t('mcpKeys.expiresAt')}</TableHead><TableHead>{t('mcpKeys.lastUsed')}</TableHead><TableHead>{t('mcpKeys.active')}</TableHead><TableHead className='w-12' />
            </TableRow></TableHeader>
            <TableBody>
              {keys.length === 0 && <TableRow><TableCell colSpan={8} className='text-center text-muted-foreground'>{t('mcpKeys.empty')}</TableCell></TableRow>}
              {keys.map((item) => <TableRow key={item.id}>
                <TableCell className='font-medium'>{item.nome}</TableCell><TableCell>{item.utenteEmail}</TableCell>
                <TableCell className='font-mono text-xs'>mcp_{item.prefisso}_…</TableCell>
                <TableCell>{item.soloLettura ? t('mcpKeys.readOnly') : t('mcpKeys.readWrite')}</TableCell><TableCell>{date(item.scadeIl)}</TableCell><TableCell>{date(item.ultimoUso)}</TableCell>
                <TableCell><Switch checked={item.attiva} aria-label={t('mcpKeys.active')} onCheckedChange={(active) => toggle.mutate({ id: item.id, active })} /></TableCell>
                <TableCell><Button variant='ghost' size='icon' aria-label={t('mcpKeys.delete')} onClick={() => { if (window.confirm(t('mcpKeys.deleteConfirm'))) remove.mutate(item.id) }}><Trash2 /></Button></TableCell>
              </TableRow>)}
            </TableBody>
          </Table>
        </div>
      </Main>
      <NewMcpKeyDialog open={newOpen} onOpenChange={setNewOpen} onCreated={(token) => { setNewOpen(false); setCreated(token); qc.invalidateQueries({ queryKey: key }) }} />
      <Dialog open={created !== null} onOpenChange={(open) => !open && setCreated(null)}>
        <DialogContent className='sm:max-w-lg'><DialogHeader><DialogTitle>{t('mcpKeys.createdTitle')}</DialogTitle><DialogDescription>{t('mcpKeys.createdHint')}</DialogDescription></DialogHeader>
          <div className='flex gap-2'><Input readOnly value={created ?? ''} className='font-mono text-xs' aria-label={t('mcpKeys.token')} /><Button variant='outline' onClick={async () => { await navigator.clipboard.writeText(created ?? ''); toast.success(t('mcpKeys.copied')) }}><Copy />{t('mcpKeys.copy')}</Button></div>
          <DialogFooter><Button onClick={() => setCreated(null)}>{t('mcpKeys.done')}</Button></DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}

function NewMcpKeyDialog({ open, onOpenChange, onCreated }: { open: boolean; onOpenChange: (open: boolean) => void; onCreated: (token: string) => void }) {
  const { t } = useI18n(); const { data: users = [] } = useUtentiSelezionabili()
  const [name, setName] = useState(''); const [userId, setUserId] = useState(''); const [readOnly, setReadOnly] = useState(false); const [duration, setDuration] = useState('settimana')
  const create = useMutation({
    mutationFn: async () => (await api.post<{ token: string }>('/admin/chiavi-mcp', { nome: name, utenteId: userId, soloLettura: readOnly, durata: duration })).data,
    onSuccess: ({ token }) => { setName(''); setUserId(''); setReadOnly(false); setDuration('settimana'); onCreated(token) }, onError: (e) => toast.error(errorMessage(e)),
  })
  return <Dialog open={open} onOpenChange={onOpenChange}><DialogContent className='sm:max-w-md'><DialogHeader><DialogTitle>{t('mcpKeys.new')}</DialogTitle><DialogDescription>{t('mcpKeys.newHint')}</DialogDescription></DialogHeader>
    <div className='grid gap-4'><div className='grid gap-2'><Label htmlFor='mcp-name'>{t('mcpKeys.name')}</Label><Input id='mcp-name' value={name} maxLength={80} onChange={(e) => setName(e.target.value)} /></div>
      <div className='grid gap-2'><Label>{t('mcpKeys.user')}</Label><Select value={userId} onValueChange={setUserId}><SelectTrigger aria-label={t('mcpKeys.user')}><SelectValue placeholder={t('mcpKeys.userHint')} /></SelectTrigger><SelectContent>{users.map((u) => <SelectItem key={u.id} value={u.id}>{u.nome} · {u.email}</SelectItem>)}</SelectContent></Select></div>
      <div className='grid gap-2'><Label>{t('mcpKeys.duration')}</Label><Select value={duration} onValueChange={setDuration}><SelectTrigger aria-label={t('mcpKeys.duration')}><SelectValue /></SelectTrigger><SelectContent>
        <SelectItem value='giorno'>{t('mcpKeys.durationDay')}</SelectItem><SelectItem value='settimana'>{t('mcpKeys.durationWeek')}</SelectItem><SelectItem value='mese'>{t('mcpKeys.durationMonth')}</SelectItem><SelectItem value='tre-mesi'>{t('mcpKeys.durationThreeMonths')}</SelectItem><SelectItem value='sei-mesi'>{t('mcpKeys.durationSixMonths')}</SelectItem><SelectItem value='anno'>{t('mcpKeys.durationYear')}</SelectItem><SelectItem value='nessuna'>{t('mcpKeys.durationNone')}</SelectItem>
      </SelectContent></Select></div>
      <div className='flex items-center gap-2'><Switch id='mcp-readonly' checked={readOnly} onCheckedChange={setReadOnly} /><Label htmlFor='mcp-readonly'>{t('mcpKeys.readOnly')}</Label></div></div>
    <DialogFooter><Button variant='outline' onClick={() => onOpenChange(false)}>{t('common.cancel')}</Button><Button onClick={() => create.mutate()} disabled={!name.trim() || !userId || create.isPending}>{t('mcpKeys.create')}</Button></DialogFooter>
  </DialogContent></Dialog>
}

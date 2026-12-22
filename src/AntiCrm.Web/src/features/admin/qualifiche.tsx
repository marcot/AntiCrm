import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Pencil, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage, type Qualifica } from '@/lib/api'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { nomiColori, useQualifiche } from '@/features/entita/catalogo'
import { QualificaBadge } from '@/features/entita/qualifica-badge'

export function QualifichePage() {
  const qc = useQueryClient()
  const { data = [] } = useQualifiche()
  const [edit, setEdit] = useState<Qualifica | 'nuova' | null>(null)
  const elimina = useMutation({
    mutationFn: async (id: number) => api.delete(`/admin/qualifiche/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['qualifiche'] }),
  })
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle title='Qualifiche' desc='Gli stati commerciali delle aziende. Una qualifica in uso si disattiva, non si elimina.'>
          <Button onClick={() => setEdit('nuova')}>
            <Plus />
            Nuova qualifica
          </Button>
        </PageTitle>
        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead scope='col'>Ordine</TableHead>
                <TableHead scope='col'>Qualifica</TableHead>
                <TableHead scope='col'>Stato</TableHead>
                <TableHead scope='col'>
                  <span className='sr-only'>Azioni</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {data.map((q) => (
                <TableRow key={q.id}>
                  <TableCell className='tabular-nums'>{q.ordine}</TableCell>
                  <TableCell>
                    <QualificaBadge nome={q.nome} />
                  </TableCell>
                  <TableCell>{q.attiva ? 'Attiva' : <Badge variant='outline'>Disattivata</Badge>}</TableCell>
                  <TableCell className='text-end'>
                    <Button variant='ghost' size='sm' onClick={() => setEdit(q)} aria-label={`Modifica ${q.nome}`}>
                      <Pencil />
                    </Button>
                    <Button variant='ghost' size='sm' onClick={() => elimina.mutate(q.id)} aria-label={`Elimina ${q.nome}`}>
                      <Trash2 />
                    </Button>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
      </Main>
      {edit && <QualificaDialog q={edit === 'nuova' ? null : edit} ordine={(data[data.length - 1]?.ordine ?? 0) + 10} onClose={() => setEdit(null)} />}
    </>
  )
}

function QualificaDialog({ q, ordine, onClose }: { q: Qualifica | null; ordine: number; onClose: () => void }) {
  const qc = useQueryClient()
  const [nome, setNome] = useState(q?.nome ?? '')
  const [colore, setColore] = useState(q?.colore ?? 'slate')
  const [ord, setOrd] = useState(String(q?.ordine ?? ordine))
  const [attiva, setAttiva] = useState(q?.attiva ?? true)
  const m = useMutation({
    mutationFn: async () => {
      const body = { nome, colore, ordine: Number(ord), attiva }
      return q ? api.put(`/admin/qualifiche/${q.id}`, body) : api.post('/admin/qualifiche', body)
    },
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['qualifiche'] })
      qc.invalidateQueries({ queryKey: ['catalogo'] })
      toast.success('Qualifica salvata')
      onClose()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className='sm:max-w-md'>
        <form className='grid gap-4' onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
          <DialogHeader>
            <DialogTitle>{q ? 'Modifica qualifica' : 'Nuova qualifica'}</DialogTitle>
          </DialogHeader>
          <div className='grid gap-1.5'>
            <Label htmlFor='q-nome'>Nome</Label>
            <Input id='q-nome' value={nome} onChange={(e) => setNome(e.target.value)} required autoFocus />
          </div>
          <div className='grid grid-cols-2 gap-3'>
            <div className='grid gap-1.5'>
              <Label htmlFor='q-colore'>Colore</Label>
              <Select value={colore} onValueChange={setColore}>
                <SelectTrigger id='q-colore' className='w-full'>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {Object.entries(nomiColori).map(([k, v]) => (
                    <SelectItem key={k} value={k}>
                      {v}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='q-ordine'>Ordine</Label>
              <Input id='q-ordine' inputMode='numeric' value={ord} onChange={(e) => setOrd(e.target.value)} />
            </div>
          </div>
          <label className='flex items-center gap-2'>
            <Switch checked={attiva} onCheckedChange={setAttiva} />
            Attiva
          </label>
          <DialogFooter>
            <Button type='button' variant='ghost' onClick={onClose}>
              Annulla
            </Button>
            <Button type='submit' disabled={!nome.trim() || m.isPending}>
              Salva
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

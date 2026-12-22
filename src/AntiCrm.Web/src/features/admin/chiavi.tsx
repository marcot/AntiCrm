import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Pencil, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage, type TipoChiave } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { useTipiChiave } from '@/features/entita/definizioni'

const norm = {
  Testo: 'Testo (minuscolo, senza spazi ai lati)',
  Url: 'URL (senza https://, www. e slash finale)',
  Dominio: 'Dominio (solo host, senza www.)',
} as const

export function ChiaviPage() {
  const qc = useQueryClient()
  const { data = [] } = useTipiChiave()
  const [edit, setEdit] = useState<TipoChiave | 'nuovo' | null>(null)
  const elimina = useMutation({
    mutationFn: async (id: number) => api.delete(`/admin/tipi-chiave/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['tipi-chiave'] }),
  })
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle title='Chiavi esterne' desc='Identificativi di altri sistemi, usabili come chiave di corrispondenza negli import.'>
          <Button onClick={() => setEdit('nuovo')}>
            <Plus />
            Nuovo tipo
          </Button>
        </PageTitle>
        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead scope='col'>Nome</TableHead>
                <TableHead scope='col'>Codice</TableHead>
                <TableHead scope='col'>Normalizzazione</TableHead>
                <TableHead scope='col'>
                  <span className='sr-only'>Azioni</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {data.map((t) => (
                <TableRow key={t.id}>
                  <TableCell className='font-medium'>{t.nome}</TableCell>
                  <TableCell className='font-mono text-sm'>{t.codice}</TableCell>
                  <TableCell>{norm[t.normalizzazione]}</TableCell>
                  <TableCell className='text-end'>
                    <Button variant='ghost' size='sm' onClick={() => setEdit(t)} aria-label={`Modifica ${t.nome}`}>
                      <Pencil />
                    </Button>
                    <Button variant='ghost' size='sm' onClick={() => elimina.mutate(t.id)} aria-label={`Elimina ${t.nome}`}>
                      <Trash2 />
                    </Button>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
      </Main>
      {edit && <TipoDialog t={edit === 'nuovo' ? null : edit} onClose={() => setEdit(null)} />}
    </>
  )
}

function TipoDialog({ t, onClose }: { t: TipoChiave | null; onClose: () => void }) {
  const qc = useQueryClient()
  const [nome, setNome] = useState(t?.nome ?? '')
  const [codice, setCodice] = useState(t?.codice ?? '')
  const [n, setN] = useState<string>(t?.normalizzazione ?? 'Testo')
  const m = useMutation({
    mutationFn: async () => {
      const body = { codice, nome, normalizzazione: n }
      return t ? api.put(`/admin/tipi-chiave/${t.id}`, body) : api.post('/admin/tipi-chiave', body)
    },
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['tipi-chiave'] })
      qc.invalidateQueries({ queryKey: ['catalogo'] })
      qc.invalidateQueries({ queryKey: ['import', 'target'] })
      toast.success('Tipo salvato')
      onClose()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className='sm:max-w-md'>
        <form className='grid gap-4' onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
          <DialogHeader>
            <DialogTitle>{t ? 'Modifica tipo di chiave' : 'Nuovo tipo di chiave'}</DialogTitle>
            <DialogDescription>Il codice non si cambia dopo la creazione.</DialogDescription>
          </DialogHeader>
          <div className='grid gap-1.5'>
            <Label htmlFor='t-nome'>Nome</Label>
            <Input id='t-nome' value={nome} onChange={(e) => setNome(e.target.value)} required autoFocus />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='t-codice'>Codice</Label>
            <Input id='t-codice' className='font-mono' value={codice} disabled={!!t} onChange={(e) => setCodice(e.target.value.toLowerCase().replace(/[^a-z0-9_]/g, '_'))} />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='t-norm'>Normalizzazione</Label>
            <Select value={n} onValueChange={setN}>
              <SelectTrigger id='t-norm' className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {Object.entries(norm).map(([k, v]) => (
                  <SelectItem key={k} value={k}>
                    {v}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <DialogFooter>
            <Button type='button' variant='ghost' onClick={onClose}>
              Annulla
            </Button>
            <Button type='submit' disabled={!nome.trim() || !codice || m.isPending}>
              Salva
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

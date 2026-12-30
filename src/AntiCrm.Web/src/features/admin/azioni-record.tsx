import { useEffect, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Pencil, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, erroreDaMostrare } from '@/lib/api'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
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
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { type Oggetto, useOggetti } from '@/features/oggetti/api'

type Ref = { tipo: string; oggettoId: number | null }
type Mapping = { sorgente: string; destinazione: string }
export type Action = {
  id: number
  etichetta: string
  tipo: string
  sorgenteTipo: string
  sorgenteOggettoId: number | null
  sorgenteNome: string | null
  destinazioneTipo: string
  destinazioneOggettoId: number | null
  destinazioneNome: string | null
  ordine: number
  attiva: boolean
}
type Field = { key: string; label: string; tipo: string }

const refKey = (r: Ref) => `${r.tipo}:${r.oggettoId ?? ''}`
const encode = (r: Ref) =>
  r.tipo === 'oggetto' ? `oggetto:${r.oggettoId}` : r.tipo
const decode = (s: string): Ref =>
  s.startsWith('oggetto:')
    ? { tipo: 'oggetto', oggettoId: Number(s.slice(8)) }
    : { tipo: s, oggettoId: null }

export function AzioniRecordPage() {
  const qc = useQueryClient()
  const { data: objects = [] } = useOggetti()
  const { data: actions = [] } = useQuery({
    queryKey: ['record-actions'],
    queryFn: async () => (await api.get<Action[]>('/admin/azioni')).data,
  })
  const [editing, setEditing] = useState<Action | 'new' | null>(null)
  const remove = async (id: number) => {
    try {
      await api.delete(`/admin/azioni/${id}`)
      await qc.invalidateQueries({ queryKey: ['record-actions'] })
      toast.success('Action eliminata')
    } catch (e) {
      const msg = erroreDaMostrare(e)
      if (msg) toast.error(msg)
    }
  }
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle
          title='Actions sui record'
          desc='Crea rapidamente un nuovo record partendo dai dati del record corrente.'
        >
          <Button onClick={() => setEditing('new')}>
            <Plus /> Nuova Action
          </Button>
        </PageTitle>
        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Etichetta</TableHead>
                <TableHead>Sorgente</TableHead>
                <TableHead>Destinazione</TableHead>
                <TableHead>Ordine</TableHead>
                <TableHead>Stato</TableHead>
                <TableHead>
                  <span className='sr-only'>Azioni</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {actions.map((a) => (
                <TableRow key={a.id}>
                  <TableCell className='font-medium'>{a.etichetta}</TableCell>
                  <TableCell>{a.sorgenteNome ?? a.sorgenteTipo}</TableCell>
                  <TableCell>
                    {a.destinazioneNome ?? a.destinazioneTipo}
                  </TableCell>
                  <TableCell>{a.ordine}</TableCell>
                  <TableCell>
                    {a.attiva ? (
                      <Badge>Attiva</Badge>
                    ) : (
                      <Badge variant='outline'>Disattivata</Badge>
                    )}
                  </TableCell>
                  <TableCell className='text-end'>
                    <Button
                      variant='ghost'
                      size='sm'
                      onClick={() => setEditing(a)}
                      aria-label={`Modifica ${a.etichetta}`}
                    >
                      <Pencil />
                    </Button>
                    <Button
                      variant='ghost'
                      size='sm'
                      onClick={() => void remove(a.id)}
                      aria-label={`Elimina ${a.etichetta}`}
                    >
                      <Trash2 />
                    </Button>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
        {editing && (
          <ActionEditor
            action={editing === 'new' ? null : editing}
            objects={objects}
            onClose={() => setEditing(null)}
          />
        )}
      </Main>
    </>
  )
}

/** Editor di un'Action. Con predefinitaSorgente (es. "oggetto:12") il record sorgente parte da quello dato. */
export function ActionEditor({
  action,
  objects,
  onClose,
  predefinitaSorgente,
}: {
  action: Action | null
  objects: Oggetto[]
  onClose: () => void
  predefinitaSorgente?: string
}) {
  const qc = useQueryClient()
  const [source, setSource] = useState(
    action
      ? encode({
          tipo: action.sorgenteTipo,
          oggettoId: action.sorgenteOggettoId,
        })
      : (predefinitaSorgente ?? encode({ tipo: 'azienda', oggettoId: null }))
  )
  const [target, setTarget] = useState(
    encode({
      tipo: action?.destinazioneTipo ?? 'contatto',
      oggettoId: action?.destinazioneOggettoId ?? null,
    })
  )
  const [label, setLabel] = useState(action?.etichetta ?? '')
  const [order, setOrder] = useState(String(action?.ordine ?? 100))
  const [active, setActive] = useState(action?.attiva ?? true)
  const [mappings, setMappings] = useState<Mapping[]>([])
  const s = decode(source)
  const d = decode(target)
  const sourceFields = useQuery({
    queryKey: ['action-fields', 'source', s.tipo, s.oggettoId],
    queryFn: async () =>
      (
        await api.get<Field[]>('/admin/azioni/campi', {
          params: {
            tipo: s.tipo,
            oggettoId: s.oggettoId ?? undefined,
            destinazione: false,
          },
        })
      ).data,
    enabled: !!source,
  })
  const targetFields = useQuery({
    queryKey: ['action-fields', 'target', d.tipo, d.oggettoId],
    queryFn: async () =>
      (
        await api.get<Field[]>('/admin/azioni/campi', {
          params: {
            tipo: d.tipo,
            oggettoId: d.oggettoId ?? undefined,
            destinazione: true,
          },
        })
      ).data,
    enabled: !!target,
  })
  useEffect(() => {
    if (!action) return
    // L'endpoint dell'elenco non espone il mapping: viene caricata la configurazione completa.
    api
      .get<{ mappature?: Mapping[] }>(`/admin/azioni/${action.id}`)
      .then((r) => setMappings(r.data.mappature ?? []))
      .catch(() => undefined)
  }, [action])
  const refs = [
    { tipo: 'azienda', oggettoId: null, label: 'Azienda' },
    { tipo: 'contatto', oggettoId: null, label: 'Contatto' },
    ...objects
      .filter((x) => x.attivo)
      .map((x) => ({
        tipo: 'oggetto',
        oggettoId: x.id,
        label: `${x.nome} (${x.name})`,
      })),
  ]
  const save = async () => {
    const body = {
      tipo: 'CreateRecord',
      etichetta: label,
      sorgenteTipo: s.tipo,
      sorgenteOggettoId: s.oggettoId,
      destinazioneTipo: d.tipo,
      destinazioneOggettoId: d.oggettoId,
      ordine: Number(order),
      attiva: active,
      mappature: mappings,
    }
    try {
      if (action) await api.put(`/admin/azioni/${action.id}`, body)
      else await api.post('/admin/azioni', body)
      await qc.invalidateQueries({ queryKey: ['record-actions'] })
      toast.success('Action salvata')
      onClose()
    } catch (e) {
      const msg = erroreDaMostrare(e)
      if (msg) toast.error(msg)
    }
  }
  const add = () =>
    setMappings((m) => [
      ...m,
      {
        sorgente: sourceFields.data?.[0]?.key ?? '',
        destinazione: targetFields.data?.[0]?.key ?? '',
      },
    ])
  return (
    <section
      className='grid gap-4 rounded-md border bg-muted/10 p-4'
      aria-label='Editor Action'
    >
      <div className='flex items-center justify-between'>
        <h2 className='font-semibold'>
          {action ? 'Modifica Action' : 'Nuova Action'}
        </h2>
        <Button type='button' variant='ghost' onClick={onClose}>
          Chiudi
        </Button>
      </div>
      <div className='grid gap-3 sm:grid-cols-2'>
        <div className='grid gap-1'>
          <Label>Record sorgente</Label>
          <Select value={source} disabled={!!action} onValueChange={setSource}>
            <SelectTrigger>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {refs.map((r) => (
                <SelectItem key={refKey(r)} value={encode(r)}>
                  {r.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <div className='grid gap-1'>
          <Label>Record creato</Label>
          <Select value={target} disabled={!!action} onValueChange={setTarget}>
            <SelectTrigger>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {refs.map((r) => (
                <SelectItem key={refKey(r)} value={encode(r)}>
                  {r.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      </div>
      <div className='grid gap-3 sm:grid-cols-[1fr_120px_auto]'>
        <div className='grid gap-1'>
          <Label htmlFor='action-label'>Etichetta</Label>
          <Input
            id='action-label'
            value={label}
            onChange={(e) => setLabel(e.target.value)}
            required
          />
        </div>
        <div className='grid gap-1'>
          <Label htmlFor='action-order'>Ordine</Label>
          <Input
            id='action-order'
            type='number'
            value={order}
            onChange={(e) => setOrder(e.target.value)}
          />
        </div>
        <label className='flex items-center gap-2 self-end pb-2 text-sm'>
          <Switch checked={active} onCheckedChange={setActive} /> Attiva
        </label>
      </div>
      <div className='grid gap-2'>
        <div className='flex items-center justify-between'>
          <div>
            <h3 className='font-medium'>Mappature</h3>
            <p className='text-sm text-muted-foreground'>
              I tipi incompatibili vengono rifiutati dal server.
            </p>
          </div>
          <Button
            type='button'
            size='sm'
            variant='outline'
            onClick={add}
            disabled={!sourceFields.data?.length || !targetFields.data?.length}
          >
            <Plus /> Aggiungi
          </Button>
        </div>
        {mappings.map((m, i) => (
          <div
            key={i}
            className='grid gap-2 sm:grid-cols-[1fr_auto_1fr_auto] sm:items-end'
          >
            <div className='grid gap-1'>
              <Label>Da</Label>
              <Select
                value={m.sorgente}
                onValueChange={(v) =>
                  setMappings((all) =>
                    all.map((x, n) => (n === i ? { ...x, sorgente: v } : x))
                  )
                }
              >
                <SelectTrigger>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {(sourceFields.data ?? []).map((f) => (
                    <SelectItem key={f.key} value={f.key}>
                      {f.label} ({f.key})
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
            <span className='hidden pb-2 sm:block'>→</span>
            <div className='grid gap-1'>
              <Label>A</Label>
              <Select
                value={m.destinazione}
                onValueChange={(v) =>
                  setMappings((all) =>
                    all.map((x, n) => (n === i ? { ...x, destinazione: v } : x))
                  )
                }
              >
                <SelectTrigger>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {(targetFields.data ?? []).map((f) => (
                    <SelectItem key={f.key} value={f.key}>
                      {f.label} ({f.key})
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
            <Button
              type='button'
              variant='ghost'
              size='sm'
              onClick={() =>
                setMappings((all) => all.filter((_, n) => n !== i))
              }
              aria-label='Rimuovi mappatura'
            >
              <Trash2 />
            </Button>
          </div>
        ))}
      </div>
      <div className='flex justify-end gap-2'>
        <Button type='button' variant='ghost' onClick={onClose}>
          Annulla
        </Button>
        <Button
          type='button'
          onClick={() => void save()}
          disabled={!label.trim() || !sourceFields.data || !targetFields.data}
        >
          Salva
        </Button>
      </div>
    </section>
  )
}

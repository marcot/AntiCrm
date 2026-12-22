import { useEffect, useMemo, useState } from 'react'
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
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { Textarea } from '@/components/ui/textarea'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { type Oggetto, useOggetti } from '@/features/oggetti/api'

type Scope = 'Azienda' | 'Contatto' | 'oggetto'
export type Rule = {
  id: number
  entita: string
  oggettoCustomId: number | null
  oggetto: string | null
  nome: string
  messaggio: string
  espressione: string
  posizioneMessaggio: 'Pagina' | 'Campo'
  campoMessaggio: string | null
  ordine: number
  attiva: boolean
  riferimenti: string[]
}
type Field = {
  key: string
  label: string
  tipo: string
  opzioni?: string[] | null
}

export function RegoleValidazionePage() {
  const qc = useQueryClient()
  const { data: objects = [] } = useOggetti()
  const { data: rules = [] } = useQuery({
    queryKey: ['validation-rules'],
    queryFn: async () =>
      (await api.get<Rule[]>('/admin/regole-validazione')).data,
  })
  const [editing, setEditing] = useState<Rule | 'new' | null>(null)
  const remove = async (id: number) => {
    try {
      await api.delete(`/admin/regole-validazione/${id}`)
      await qc.invalidateQueries({ queryKey: ['validation-rules'] })
      toast.success('Regola eliminata')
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
          title='Regole di validazione'
          desc='Blocca la creazione o la modifica quando una formula restituisce true.'
        >
          <Button onClick={() => setEditing('new')}>
            <Plus /> Nuova regola
          </Button>
        </PageTitle>
        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Ambito</TableHead>
                <TableHead>Nome</TableHead>
                <TableHead>Formula</TableHead>
                <TableHead>Messaggio</TableHead>
                <TableHead>Posizione</TableHead>
                <TableHead>Stato</TableHead>
                <TableHead>
                  <span className='sr-only'>Azioni</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {rules.map((r) => (
                <TableRow key={r.id}>
                  <TableCell>{r.oggetto ?? r.entita}</TableCell>
                  <TableCell className='font-medium'>{r.nome}</TableCell>
                  <TableCell className='max-w-72 truncate font-mono text-xs'>
                    {r.espressione}
                  </TableCell>
                  <TableCell>{r.messaggio}</TableCell>
                  <TableCell>
                    {r.posizioneMessaggio === 'Campo'
                      ? `Campo: ${r.campoMessaggio}`
                      : 'In cima'}
                  </TableCell>
                  <TableCell>
                    {r.attiva ? (
                      <Badge>Attiva</Badge>
                    ) : (
                      <Badge variant='outline'>Disattivata</Badge>
                    )}
                  </TableCell>
                  <TableCell className='text-end'>
                    <Button
                      variant='ghost'
                      size='sm'
                      onClick={() => setEditing(r)}
                      aria-label={`Modifica ${r.nome}`}
                    >
                      <Pencil />
                    </Button>
                    <Button
                      variant='ghost'
                      size='sm'
                      onClick={() => void remove(r.id)}
                      aria-label={`Elimina ${r.nome}`}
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
          <RuleEditor
            rule={editing === 'new' ? null : editing}
            objects={objects}
            onClose={() => setEditing(null)}
          />
        )}
      </Main>
    </>
  )
}

/** Editor di una regola. Con fissaOggettoId l'ambito è l'oggetto dato e non si cambia (scheda dell'Object Manager). */
export function RuleEditor({
  rule,
  objects,
  onClose,
  fissaOggettoId,
  fissaEntita,
}: {
  rule: Rule | null
  objects: Oggetto[]
  onClose: () => void
  fissaOggettoId?: number
  fissaEntita?: 'Azienda' | 'Contatto'
}) {
  const qc = useQueryClient()
  const [scope, setScope] = useState<Scope>(
    fissaOggettoId || rule?.oggettoCustomId
      ? 'oggetto'
      : fissaEntita ?? ((rule?.entita as Scope) || 'Azienda')
  )
  const [objectId, setObjectId] = useState(
    String(fissaOggettoId ?? rule?.oggettoCustomId ?? '')
  )
  const [name, setName] = useState(rule?.nome ?? '')
  const [message, setMessage] = useState(rule?.messaggio ?? '')
  const [formula, setFormula] = useState(rule?.espressione ?? '')
  const [position, setPosition] = useState(rule?.posizioneMessaggio ?? 'Pagina')
  const [field, setField] = useState(rule?.campoMessaggio ?? '')
  const [order, setOrder] = useState(String(rule?.ordine ?? 100))
  const [active, setActive] = useState(rule?.attiva ?? true)
  const catalogScope = scope === 'oggetto' ? 'Azienda' : scope
  const { data: fields = [] } = useQuery({
    queryKey: ['validation-catalog', catalogScope, objectId],
    enabled: scope !== 'oggetto' || !!objectId,
    queryFn: async () =>
      (
        await api.get<Field[]>('/admin/regole-validazione/catalogo', {
          params: {
            entita: catalogScope,
            ...(scope === 'oggetto' ? { oggettoId: Number(objectId) } : {}),
          },
        })
      ).data,
  })
  const choices = useMemo(
    () =>
      fields.filter(
        (x) =>
          !x.key.startsWith('relazione') &&
          x.key !== 'custom.nome' &&
          x.key !== 'titolo'
      ),
    [fields]
  )
  useEffect(() => {
    if (position === 'Pagina') setField('')
  }, [position])
  const insert = (key: string) =>
    setFormula((v) => `${v}${v && !v.endsWith(' ') ? ' ' : ''}[${key}]`)
  const save = async () => {
    const body = {
      entita: scope === 'oggetto' ? 'Azienda' : scope,
      oggettoCustomId: scope === 'oggetto' ? Number(objectId) : null,
      nome: name,
      messaggio: message,
      espressione: formula,
      posizioneMessaggio: position,
      campoMessaggio: position === 'Campo' ? field : null,
      ordine: Number(order),
      attiva: active,
    }
    try {
      await api.post('/admin/regole-validazione/valida', body)
      if (rule) await api.put(`/admin/regole-validazione/${rule.id}`, body)
      else await api.post('/admin/regole-validazione', body)
      await qc.invalidateQueries({ queryKey: ['validation-rules'] })
      toast.success('Regola salvata')
      onClose()
    } catch (e) {
      const msg = erroreDaMostrare(e)
      if (msg) toast.error(msg)
    }
  }
  return (
    <section
      className='grid gap-4 rounded-md border bg-muted/10 p-4'
      aria-label='Editor regola di validazione'
    >
      <div className='flex items-center justify-between'>
        <h2 className='font-semibold'>
          {rule ? 'Modifica regola' : 'Nuova regola'}
        </h2>
        <Button type='button' variant='ghost' onClick={onClose}>
          Chiudi
        </Button>
      </div>
      <div className='grid gap-3 sm:grid-cols-3'>
        <div className='grid gap-1'>
          <Label>Ambito</Label>
          <Select
            value={scope}
            disabled={!!rule || !!fissaOggettoId || !!fissaEntita}
            onValueChange={(v) => {
              setScope(v as Scope)
              setObjectId('')
            }}
          >
            <SelectTrigger>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value='Azienda'>Azienda</SelectItem>
              <SelectItem value='Contatto'>Contatto</SelectItem>
              <SelectItem value='oggetto'>Oggetto custom</SelectItem>
            </SelectContent>
          </Select>
        </div>
        {scope === 'oggetto' && (
          <div className='grid gap-1 sm:col-span-2'>
            <Label>Oggetto custom</Label>
            <Select
              value={objectId}
              disabled={!!rule || !!fissaOggettoId || !!fissaEntita}
              onValueChange={setObjectId}
            >
              <SelectTrigger>
                <SelectValue placeholder='Scegli un oggetto' />
              </SelectTrigger>
              <SelectContent>
                {objects
                  .filter((x) => x.attivo)
                  .map((x) => (
                    <SelectItem key={x.id} value={String(x.id)}>
                      {x.nome} ({x.name})
                    </SelectItem>
                  ))}
              </SelectContent>
            </Select>
          </div>
        )}
      </div>
      <div className='grid gap-3 sm:grid-cols-2'>
        <div className='grid gap-1'>
          <Label htmlFor='rule-name'>Nome</Label>
          <Input
            id='rule-name'
            value={name}
            onChange={(e) => setName(e.target.value)}
            required
          />
        </div>
        <div className='grid gap-1'>
          <Label htmlFor='rule-order'>Ordine</Label>
          <Input
            id='rule-order'
            type='number'
            value={order}
            onChange={(e) => setOrder(e.target.value)}
          />
        </div>
      </div>
      <div className='grid gap-1'>
        <Label htmlFor='rule-message'>Messaggio di errore</Label>
        <Input
          id='rule-message'
          value={message}
          onChange={(e) => setMessage(e.target.value)}
          required
        />
      </div>
      <div className='grid gap-1'>
        <Label htmlFor='rule-formula'>
          Formula (true blocca il salvataggio)
        </Label>
        <Textarea
          id='rule-formula'
          rows={4}
          value={formula}
          onChange={(e) => setFormula(e.target.value)}
          placeholder='[email] = ""'
          required
        />
        <div className='flex flex-wrap gap-1'>
          {choices.map((x) => (
            <Button
              key={x.key}
              type='button'
              size='sm'
              variant='outline'
              onClick={() => insert(x.key)}
            >
              {x.key}
            </Button>
          ))}
        </div>
      </div>
      <div className='grid gap-3 sm:grid-cols-3'>
        <div className='grid gap-1'>
          <Label>Mostra messaggio</Label>
          <Select
            value={position}
            onValueChange={(v) => setPosition(v as 'Pagina' | 'Campo')}
          >
            <SelectTrigger>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value='Pagina'>In cima alla pagina</SelectItem>
              <SelectItem value='Campo'>Vicino al campo</SelectItem>
            </SelectContent>
          </Select>
        </div>
        {position === 'Campo' && (
          <div className='grid gap-1 sm:col-span-2'>
            <Label>Campo</Label>
            <Select value={field} onValueChange={setField}>
              <SelectTrigger>
                <SelectValue placeholder='Scegli il campo' />
              </SelectTrigger>
              <SelectContent>
                {choices.map((x) => (
                  <SelectItem key={x.key} value={x.key}>
                    {x.label} ({x.key})
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
        )}
      </div>
      <label className='flex items-center gap-2 text-sm'>
        <input
          type='checkbox'
          checked={active}
          onChange={(e) => setActive(e.target.checked)}
        />{' '}
        Attiva
      </label>
      <div className='flex justify-end gap-2'>
        <Button type='button' variant='ghost' onClick={onClose}>
          Annulla
        </Button>
        <Button
          type='button'
          onClick={() => void save()}
          disabled={
            !name.trim() ||
            !message.trim() ||
            !formula.trim() ||
            (scope === 'oggetto' && !objectId)
          }
        >
          Salva
        </Button>
      </div>
    </section>
  )
}

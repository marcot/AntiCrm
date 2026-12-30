import { useState } from 'react'
import { toast } from 'sonner'
import { api, conConfermaDipendenze, erroreDaMostrare } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import type { DefRelazione, Oggetto } from './api'

const key = (name: string) => name.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^a-z0-9]+/g, '_').replace(/^_|_$/g, '').slice(0, 64)
const decode = (value: string): [string, number | null] => value.startsWith('oggetto:') ? ['oggetto', Number(value.slice(8))] : [value, null]
const encode = (type: string, id: number | null) => type === 'oggetto' ? `oggetto:${id}` : type

export function RelazioneEditor({ def, objects, onClose, onSaved }: { def: DefRelazione; objects: Oggetto[]; onClose: () => void; onSaved: () => void }) {
  const [source, setSource] = useState(encode(def.sorgenteTipo, def.sorgenteOggettoId))
  const [target, setTarget] = useState(encode(def.destinazioneTipo, def.destinazioneOggettoId))
  const [name, setName] = useState(def.etichetta)
  const [chiave, setChiave] = useState(def.name)
  const [inverse, setInverse] = useState(def.etichettaInversa)
  const [required, setRequired] = useState(def.obbligatoria)
  const [active, setActive] = useState(def.attiva)
  const [busy, setBusy] = useState(false)
  const types = [{ code: 'azienda', name: 'Azienda' }, { code: 'contatto', name: 'Contatto' }, ...objects.filter((x) => x.attivo).map((o) => ({ code: `oggetto:${o.id}`, name: o.nome }))]
  const save = async () => {
    const [sType, sId] = decode(source)
    const [tType, tId] = decode(target)
    setBusy(true)
    try {
      const body = { sorgenteTipo: sType, sorgenteOggettoId: sId, destinazioneTipo: tType, destinazioneOggettoId: tId, name: chiave, etichetta: name, etichettaInversa: inverse, obbligatoria: required, attiva: active }
      if (def.id) await conConfermaDipendenze((params) => api.put(`/admin/relazioni/${def.id}`, body, { params })); else await api.post('/admin/relazioni', body)
      onSaved()
      toast.success('Relazione salvata')
      onClose()
    } catch (e) {
      const msg = erroreDaMostrare(e)
      if (msg) toast.error(msg)
    } finally {
      setBusy(false)
    }
  }
  return (
    <section className='grid gap-3 rounded-md border p-4' aria-label='Editor campo Relazione'>
      <h2 className='font-semibold'>{def.id ? 'Modifica campo Relazione' : 'Nuovo campo Relazione'}</h2>
      <form className='grid gap-4' onSubmit={(e) => { e.preventDefault(); void save() }}>
        <div className='grid gap-3 sm:grid-cols-2'>
          <div className='grid gap-1'><Label htmlFor='rel-source'>Oggetto con il campo</Label><Select value={source} disabled={!!def.id} onValueChange={setSource}><SelectTrigger id='rel-source'><SelectValue /></SelectTrigger><SelectContent>{types.map((x) => <SelectItem key={x.code} value={x.code}>{x.name}</SelectItem>)}</SelectContent></Select></div>
          <div className='grid gap-1'><Label htmlFor='rel-target'>Oggetto da collegare</Label><Select value={target} disabled={!!def.id} onValueChange={setTarget}><SelectTrigger id='rel-target'><SelectValue /></SelectTrigger><SelectContent>{types.map((x) => <SelectItem key={x.code} value={x.code}>{x.name}</SelectItem>)}</SelectContent></Select></div>
        </div>
        <div className='grid gap-3 sm:grid-cols-3'>
          <div className='grid gap-1'><Label htmlFor='rel-label'>Etichetta del campo</Label><Input id='rel-label' value={name} onChange={(e) => { setName(e.target.value); if (!def.id) setChiave(key(e.target.value)) }} placeholder='Azienda' required /></div>
          <div className='grid gap-1'><Label htmlFor='rel-key'>Developer Name</Label><Input id='rel-key' value={chiave} onChange={(e) => setChiave(key(e.target.value))} className='font-mono' disabled={!!def.id} required /></div>
          <div className='grid gap-1'><Label htmlFor='rel-inverse'>Etichetta inversa</Label><Input id='rel-inverse' value={inverse} onChange={(e) => setInverse(e.target.value)} placeholder='Progetti' required /></div>
        </div>
        <label className='flex items-center gap-2 text-sm'><Switch checked={required} onCheckedChange={setRequired} disabled={!!def.id || decode(source)[0] !== 'oggetto'} /> Obbligatoria (solo su nuovi oggetti custom)</label>
        <label className='flex items-center gap-2 text-sm'><Switch checked={active} onCheckedChange={setActive} /> Attiva</label>
        <div className='flex justify-end gap-2'><Button type='button' variant='ghost' onClick={onClose}>Annulla</Button><Button type='submit' disabled={busy || !name.trim() || !inverse.trim() || !chiave}>Salva relazione</Button></div>
      </form>
    </section>
  )
}

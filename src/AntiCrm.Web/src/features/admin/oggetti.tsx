import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import  '@tanstack/react-router'
import { toast } from 'sonner'
import { api, conConfermaDipendenze, erroreDaMostrare } from '@/lib/api'
import  '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { Textarea } from '@/components/ui/textarea'
import  '@/components/layout/main'
import { formatData } from '@/lib/format'
import { SelettoreColoreEvidenza } from '@/features/entita/colore-evidenza'
import { funzioniData, normalizzaFunzioneData, SCARTO_MASSIMO_GIORNI, valutaFunzioneData } from '@/features/oggetti/default-data'
import { type Campo } from '@/features/oggetti/api'

const key = (name: string) => name.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^a-z0-9]+/g, '_').replace(/^_|_$/g, '').slice(0, 64)
const tipi = ['Testo', 'TestoLungo', 'TestoArea', 'TestoRich', 'Numero', 'Valuta', 'Percentuale', 'Url', 'Lista', 'ListaMultipla', 'Data', 'DataOra', 'Ora', 'Booleano', 'Email', 'Telefono', 'Geolocalizzazione', 'AutoNumero', 'Relazione'] as const
const etichetteTipo: Record<(typeof tipi)[number], string> = { Testo: 'Testo', TestoLungo: 'Testo lungo', TestoArea: 'Area testo', TestoRich: 'Testo ricco', Numero: 'Numero', Valuta: 'Valuta', Percentuale: 'Percentuale', Url: 'URL', Lista: 'Lista di valori', ListaMultipla: 'Lista multipla', Data: 'Data', DataOra: 'Data e ora', Ora: 'Ora', Booleano: 'Sì/No', Email: 'Email', Telefono: 'Telefono', Geolocalizzazione: 'Geolocalizzazione', AutoNumero: 'Auto Number', Relazione: 'Relazione' }

type ModoData = 'nessuno' | 'fissa' | 'scarto' | (typeof funzioniData)[number][0]

function modoDi(v: string): ModoData {
  if (!v) return 'nessuno'
  const f = normalizzaFunzioneData(v)
  if (!f) return 'fissa'
  return /^TODAY[+-]/.test(f) ? 'scarto' : (f as ModoData)
}

/** Default di un campo Data: nessuno, una data fissa, una funzione (TODAY, NEXT_WEEK…) oppure Oggi ± N giorni. */
function DefaultData({ value, onChange }: { value: string; onChange: (v: string) => void }) {
  const [modo, setModo] = useState<ModoData>(() => modoDi(value))
  const scarto = /^TODAY([+-])(\d+)$/.exec(normalizzaFunzioneData(value) ?? '')
  const segno = scarto?.[1] ?? '+'
  const giorni = scarto?.[2] ?? ''
  const cambiaModo = (m: ModoData) => {
    setModo(m)
    onChange(m === 'nessuno' || m === 'fissa' ? '' : m === 'scarto' ? 'TODAY+1' : m)
  }
  const anteprima = valutaFunzioneData(value)
  return (
    <div className='grid gap-2'>
      <Select value={modo} onValueChange={(v) => cambiaModo(v as ModoData)}>
        <SelectTrigger id='campo-default' className='w-64'>
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          <SelectItem value='nessuno'>Nessuno</SelectItem>
          <SelectItem value='fissa'>Data fissa</SelectItem>
          {funzioniData.map(([nome, etichetta]) => (
            <SelectItem key={nome} value={nome}>
              {etichetta} ({nome})
            </SelectItem>
          ))}
          <SelectItem value='scarto'>Oggi ± giorni (TODAY+N)</SelectItem>
        </SelectContent>
      </Select>
      {modo === 'fissa' && <Input aria-label='Data fissa' className='max-w-48' type='date' value={value} onChange={(e) => onChange(e.target.value)} />}
      {modo === 'scarto' && (
        <div className='flex items-center gap-2'>
          <Select value={segno} onValueChange={(sg) => onChange(`TODAY${sg}${giorni || 1}`)}>
            <SelectTrigger aria-label='Direzione' className='w-36'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value='+'>Dopo oggi</SelectItem>
              <SelectItem value='-'>Prima di oggi</SelectItem>
            </SelectContent>
          </Select>
          <Input
            aria-label='Numero di giorni'
            className='w-24'
            type='number'
            min={1}
            max={SCARTO_MASSIMO_GIORNI}
            value={giorni}
            onChange={(e) => onChange(e.target.value ? `TODAY${segno}${e.target.value}` : '')}
          />
          <span className='text-sm text-muted-foreground'>giorni</span>
        </div>
      )}
      {anteprima && modo !== 'fissa' && (
        <p className='text-xs text-muted-foreground'>
          Oggi darebbe: <span className='text-foreground tabular-nums'>{formatData(anteprima)}</span>
        </p>
      )}
      {modo === 'scarto' && !anteprima && <p className='text-xs text-destructive'>Inserisci da 1 a {SCARTO_MASSIMO_GIORNI} giorni.</p>}
    </div>
  )
}

export function CampoEditor({ field, onClose, onRelazione }: { field: Campo; onClose: () => void; onRelazione: () => void }) {
  const qc = useQueryClient()
  const [name, setName] = useState(field.etichetta)
  const [chiave, setChiave] = useState(field.name)
  const [tipo, setTipo] = useState<string>(field.tipo)
  const [options, setOptions] = useState(field.opzioni?.join('\n') ?? '')
  const [required, setRequired] = useState(field.obbligatorio)
  const [active, setActive] = useState(field.attivo)
  const [visible, setVisible] = useState(field.visibileInLista ?? true)
  const [unique, setUnique] = useState(field.unico ?? false)
  const [predefinito, setPredefinito] = useState(field.default ?? '')
  const [codiceValuta, setCodiceValuta] = useState(field.codiceValuta ?? 'EUR')
  const [scala, setScala] = useState(String(field.scala ?? 2))
  const [formatoAutoNumero, setFormatoAutoNumero] = useState(field.formatoAutoNumero ?? '{0:0000}')
  const [colore, setColore] = useState<string | null>(field.colore ?? null)
  const [busy, setBusy] = useState(false)
  const puoEssereUnico = tipo !== 'Booleano' && tipo !== 'TestoLungo'
  const save = async () => {
    setBusy(true)
    try {
    const body = { name: chiave, etichetta: name, tipo, opzioni: tipo === 'Lista' || tipo === 'ListaMultipla' ? options.split('\n').map((x) => x.trim()).filter(Boolean) : null, obbligatorio: required, ordine: field.ordine, attivo: active, visibileInLista: visible, unico: unique && puoEssereUnico, default: unique ? null : predefinito || null, codiceValuta: tipo === 'Valuta' ? codiceValuta : null, scala: tipo === 'Valuta' || tipo === 'Percentuale' ? Number(scala) : null, formatoAutoNumero: tipo === 'AutoNumero' ? formatoAutoNumero : null, colore }
      if (field.id) await conConfermaDipendenze((params) => api.put(`/admin/oggetti/${field.oggettoCustomId}/campi/${field.id}`, body, { params }))
      else await api.post(`/admin/oggetti/${field.oggettoCustomId}/campi`, body)
      qc.invalidateQueries({ queryKey: ['admin-oggetto-campi', field.oggettoCustomId] }); qc.invalidateQueries({ queryKey: ['oggetto', field.oggettoCustomId] }); qc.invalidateQueries({ queryKey: ['oggetto-cat', field.oggettoCustomId] }); toast.success('Campo salvato'); onClose()
    } catch (e) { const msg = erroreDaMostrare(e); if (msg) toast.error(msg) }
    finally { setBusy(false) }
  }
  return <form className='grid gap-3 rounded-md border bg-muted/20 p-4' onSubmit={(e) => { e.preventDefault(); void save() }}>
    <h3 className='font-semibold'>{field.id ? `Modifica ${field.etichetta}` : 'Nuovo campo'}</h3>
    <div className='grid gap-3 sm:grid-cols-2'><div className='grid gap-1'><Label htmlFor='campo-label'>Etichetta</Label><Input id='campo-label' value={name} onChange={(e) => { setName(e.target.value); if (!field.id) setChiave(key(e.target.value)) }} required /></div><div className='grid gap-1'><Label htmlFor='campo-chiave'>Developer Name</Label><Input id='campo-chiave' className='font-mono' value={chiave} onChange={(e) => setChiave(key(e.target.value))} disabled={!!field.id} required /></div></div>
    <div className='grid gap-1'><Label htmlFor='campo-tipo'>Tipo del campo</Label><Select value={tipo} disabled={!!field.id} onValueChange={(v) => v === 'Relazione' ? onRelazione() : setTipo(v)}><SelectTrigger id='campo-tipo' className='w-52'><SelectValue /></SelectTrigger><SelectContent>{tipi.map((t) => <SelectItem key={t} value={t}>{etichetteTipo[t]}</SelectItem>)}</SelectContent></Select></div>
    {(tipo === 'Lista' || tipo === 'ListaMultipla') && <div className='grid gap-1'><Label htmlFor='campo-opzioni'>Opzioni, una per riga</Label><Textarea id='campo-opzioni' value={options} onChange={(e) => setOptions(e.target.value)} /></div>}
    {tipo === 'Valuta' && <div className='grid grid-cols-2 gap-2'><Input aria-label='Codice valuta' value={codiceValuta} onChange={(e) => setCodiceValuta(e.target.value.toUpperCase())} maxLength={3} /><Input aria-label='Scala valuta' type='number' min={0} max={6} value={scala} onChange={(e) => setScala(e.target.value)} /></div>}
    {tipo === 'Percentuale' && <Input aria-label='Scala percentuale' type='number' min={0} max={6} value={scala} onChange={(e) => setScala(e.target.value)} />}
    {tipo === 'AutoNumero' && <Input aria-label='Formato Auto Number' value={formatoAutoNumero} onChange={(e) => setFormatoAutoNumero(e.target.value)} placeholder='{0:0000}' />}
    <label className='flex items-center gap-2 text-sm'><Switch checked={required} onCheckedChange={setRequired} disabled={field.sistema} /> Obbligatorio</label>
    <label className='flex items-center gap-2 text-sm'><Switch checked={active} onCheckedChange={setActive} disabled={field.sistema} /> Attivo</label>
    <label className='flex items-center gap-2 text-sm'><Switch checked={visible} onCheckedChange={setVisible} /> Colonna visibile nella lista</label>
    <div className='grid gap-1'><Label htmlFor='campo-colore'>Colore</Label><SelettoreColoreEvidenza id='campo-colore' value={colore} onChange={setColore} /><p className='text-xs text-muted-foreground'>Colora i valori del campo nelle liste. Predefinito = aspetto standard.</p></div>
    {puoEssereUnico && <label className='flex items-center gap-2 text-sm'><Switch checked={unique} onCheckedChange={setUnique} /> Valore unico fra i record (es. un codice)</label>}
    {!unique && tipo !== 'TestoLungo' && <div className='grid gap-1'><Label htmlFor='campo-default'>Valore di default</Label>{tipo === 'Booleano' ? <Select value={predefinito || 'nessuno'} onValueChange={(v) => setPredefinito(v === 'nessuno' ? '' : v)}><SelectTrigger id='campo-default' className='w-52'><SelectValue /></SelectTrigger><SelectContent><SelectItem value='nessuno'>Nessuno</SelectItem><SelectItem value='true'>Sì</SelectItem><SelectItem value='false'>No</SelectItem></SelectContent></Select> : tipo === 'Data' ? <DefaultData value={predefinito} onChange={setPredefinito} /> : <Input id='campo-default' className='max-w-sm' type='text' value={predefinito} onChange={(e) => setPredefinito(e.target.value)} />}<p className='text-xs text-muted-foreground'>Precompila il form dei nuovi record; non cambia quelli esistenti.{tipo === 'Lista' ? ' Deve essere una delle opzioni.' : ''}{tipo === 'Data' ? ' Una funzione (es. Oggi) è valutata ogni volta che si apre il form.' : ''}</p></div>}
    <div className='flex justify-end gap-2'><Button type='button' variant='ghost' onClick={onClose}>Annulla</Button><Button type='submit' disabled={busy || !chiave || !name.trim()}>Salva campo</Button></div>
  </form>
}

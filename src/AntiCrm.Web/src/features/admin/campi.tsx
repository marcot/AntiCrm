import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { api, conConfermaDipendenze, erroreDaMostrare, type CampoCustom } from '@/lib/api'
import  '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { Textarea } from '@/components/ui/textarea'
import  '@/components/layout/main'
import { SelettoreColoreEvidenza } from '@/features/entita/colore-evidenza'
import  '@/features/entita/definizioni'
import  '@/features/oggetti/relazioni-admin'

const tipi = { Testo: 'Testo', TestoLungo: 'Testo lungo', TestoArea: 'Area testo', TestoRich: 'Testo ricco', Numero: 'Numero', Valuta: 'Valuta', Percentuale: 'Percentuale', Url: 'URL', Lista: 'Lista di valori', ListaMultipla: 'Lista multipla', Data: 'Data', DataOra: 'Data e ora', Ora: 'Ora', Booleano: 'Sì/No', Email: 'Email', Telefono: 'Telefono', Geolocalizzazione: 'Geolocalizzazione', AutoNumero: 'Auto Number', Formula: 'Formula' } as const

/** Campo custom di Azienda o Contatto. `entitaIniziale` preimposta l'entità quando il campo è nuovo. */
export function CampoDialog({ campo, onClose, entitaIniziale = 'Azienda' }: { campo: CampoCustom | null; onClose: () => void; entitaIniziale?: 'Azienda' | 'Contatto' }) {
  const qc = useQueryClient()
  const [entita, setEntita] = useState<string>(campo?.entita ?? entitaIniziale)
  const [etichetta, setEtichetta] = useState(campo?.etichetta ?? '')
  const [chiave, setChiave] = useState(campo?.name ?? '')
  const [tipo, setTipo] = useState<string>(campo?.tipo ?? 'Testo')
  const [opzioni, setOpzioni] = useState((campo?.opzioni ?? []).join('\n'))
  const [predefinito, setPredefinito] = useState(campo?.default ?? '')
  const [codiceValuta, setCodiceValuta] = useState(campo?.codiceValuta ?? 'EUR')
  const [scala, setScala] = useState(String(campo?.scala ?? 2))
  const [formatoAutoNumero, setFormatoAutoNumero] = useState(campo?.formatoAutoNumero ?? '{0:0000}')
  const [colore, setColore] = useState<string | null>(campo?.colore ?? null)
  const [ordine, setOrdine] = useState(String(campo?.ordine ?? 100))
  const [visibile, setVisibile] = useState(campo?.visibileInLista ?? true)
  const [attivo, setAttivo] = useState(campo?.attivo ?? true)
  const chiaveAuto = (s: string) =>
    s.toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/[^a-z0-9]+/g, '_').replace(/^_|_$/g, '').slice(0, 64)
  const m = useMutation({
    mutationFn: async () => {
      const body = {
        entita, name: chiave, etichetta, tipo, ordine: Number(ordine), visibileInLista: visibile, attivo,
        default: predefinito || null,
        codiceValuta: tipo === 'Valuta' ? codiceValuta : null, scala: tipo === 'Valuta' || tipo === 'Percentuale' ? Number(scala) : null,
        formatoAutoNumero: tipo === 'AutoNumero' ? formatoAutoNumero : null, colore,
        opzioni: tipo === 'Lista' || tipo === 'ListaMultipla' ? opzioni.split('\n').map((x) => x.trim()).filter(Boolean) : null,
      }
      return campo
        ? conConfermaDipendenze((params) => api.put(`/admin/campi-custom/${campo.id}`, body, { params }))
        : api.post('/admin/campi-custom', body)
    },
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['campi-custom'] })
      qc.invalidateQueries({ queryKey: ['catalogo'] })
      qc.invalidateQueries({ queryKey: ['import', 'target'] })
      toast.success('Campo salvato')
      onClose()
    },
    onError: (e) => {
      const msg = erroreDaMostrare(e)
      if (msg) toast.error(msg)
    },
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className='sm:max-w-lg'>
        <form className='grid gap-4' onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
          <DialogHeader>
            <DialogTitle>{campo ? 'Modifica campo' : 'Nuovo campo custom'}</DialogTitle>
            <DialogDescription>Entità e Developer Name non si cambiano dopo la creazione.</DialogDescription>
          </DialogHeader>
          <div className='grid grid-cols-2 gap-3'>
            <div className='grid gap-1.5'>
              <Label htmlFor='c-entita'>Entità</Label>
              <Select value={entita} onValueChange={setEntita} disabled={!!campo}>
                <SelectTrigger id='c-entita' className='w-full'>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value='Azienda'>Azienda</SelectItem>
                  <SelectItem value='Contatto'>Contatto</SelectItem>
                </SelectContent>
              </Select>
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='c-tipo'>Tipo</Label>
              <Select value={tipo} onValueChange={setTipo} disabled={!!campo?.protetto}>
                <SelectTrigger id='c-tipo' className='w-full'>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {Object.entries(tipi).map(([k, v]) => (
                    <SelectItem key={k} value={k}>
                      {v}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='c-etichetta'>Etichetta</Label>
            <Input
              id='c-etichetta'
              value={etichetta}
              onChange={(e) => {
                setEtichetta(e.target.value)
                if (!campo) setChiave(chiaveAuto(e.target.value))
              }}
              required
              autoFocus
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='c-chiave'>Developer Name</Label>
            <Input id='c-chiave' value={chiave} onChange={(e) => setChiave(chiaveAuto(e.target.value))} disabled={!!campo} className='font-mono' />
          </div>
          {(tipo === 'Lista' || tipo === 'ListaMultipla') && (
            <div className='grid gap-1.5'>
              <Label htmlFor='c-opzioni'>Valori ammessi (uno per riga)</Label>
              <Textarea id='c-opzioni' rows={4} value={opzioni} onChange={(e) => setOpzioni(e.target.value)} disabled={!!campo?.protetto} />
            </div>
          )}
          {tipo === 'Valuta' && <div className='grid grid-cols-2 gap-2'><Input aria-label='Codice valuta' value={codiceValuta} onChange={(e) => setCodiceValuta(e.target.value.toUpperCase())} maxLength={3} /><Input aria-label='Scala valuta' type='number' min={0} max={6} value={scala} onChange={(e) => setScala(e.target.value)} /></div>}
          {tipo === 'Percentuale' && <Input aria-label='Scala percentuale' type='number' min={0} max={6} value={scala} onChange={(e) => setScala(e.target.value)} disabled={!!campo?.protetto} />}
          {tipo === 'AutoNumero' && <Input aria-label='Formato Auto Number' value={formatoAutoNumero} onChange={(e) => setFormatoAutoNumero(e.target.value)} placeholder='{0:0000}' />}
          {tipo !== 'TestoLungo' && (
            <div className='grid gap-1.5'>
              <Label htmlFor='c-default'>Valore di default</Label>
              {tipo === 'Booleano' ? (
                <Select value={predefinito || 'nessuno'} onValueChange={(v) => setPredefinito(v === 'nessuno' ? '' : v)}>
                  <SelectTrigger id='c-default' className='w-52'><SelectValue /></SelectTrigger>
                  <SelectContent><SelectItem value='nessuno'>Nessuno</SelectItem><SelectItem value='true'>Sì</SelectItem><SelectItem value='false'>No</SelectItem></SelectContent>
                </Select>
              ) : <Input id='c-default' value={predefinito} onChange={(e) => setPredefinito(e.target.value)} placeholder='Nessun default' />}
              <p className='text-xs text-muted-foreground'>Viene mostrato nei nuovi record e applicato dal server se il campo resta vuoto.</p>
            </div>
          )}
          <div className='grid gap-1.5'>
            <Label htmlFor='c-colore'>Colore</Label>
            <SelettoreColoreEvidenza id='c-colore' value={colore} onChange={setColore} />
            <p className='text-xs text-muted-foreground'>Colora i valori del campo nelle liste. Predefinito = aspetto standard.</p>
          </div>
          <div className='grid grid-cols-2 items-end gap-3'>
            <div className='grid gap-1.5'>
              <Label htmlFor='c-ordine'>Ordine</Label>
              <Input id='c-ordine' inputMode='numeric' value={ordine} onChange={(e) => setOrdine(e.target.value)} />
            </div>
            <div className='grid gap-2'>
              <label className='flex items-center gap-2 text-sm'>
                <Switch checked={visibile} onCheckedChange={setVisibile} />
                Visibile in lista per default
              </label>
              <label className='flex items-center gap-2 text-sm'>
                <Switch checked={attivo} onCheckedChange={setAttivo} />
                Attivo
              </label>
            </div>
          </div>
          <DialogFooter>
            <Button type='button' variant='ghost' onClick={onClose}>
              Annulla
            </Button>
            <Button type='submit' disabled={!etichetta.trim() || !chiave || m.isPending}>
              Salva
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

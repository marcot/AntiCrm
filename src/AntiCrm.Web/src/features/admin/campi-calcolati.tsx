import { useState, useRef } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CircleHelp, Braces } from 'lucide-react'
import { toast } from 'sonner'
import { api, conConfermaDipendenze, erroreDaMostrare, errorMessage, type CampoCalcolato } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { Alert, AlertDescription } from '@/components/ui/alert'
import  '@/components/ui/badge'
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
import { Textarea } from '@/components/ui/textarea'
import  '@/components/layout/main'
import { tipiCalcolato } from '@/features/entita/tipi-calcolato'
import { AiutoFormula, inserisciAlCursore, useRiferimentiFormula } from '@/features/entita/aiuto-formula'
import { useOggetti } from '@/features/oggetti/api'
import { SelettoreColoreEvidenza } from '@/features/entita/colore-evidenza'

type Funzione = { nome: string; firma: string; descrizione: string }
type Aiuto = {
  funzioni: Funzione[]
  nonSupportate: string[]
  esempi: {
    titolo: string
    tipo: string
    entita: string
    espressione: string
  }[]
}
type Anteprima = { record: string; valore: unknown; tipo: string }

export function useCampiCalcolati() {
  return useQuery({
    queryKey: ['campi-calcolati'],
    queryFn: async () =>
      (await api.get<CampoCalcolato[]>('/admin/campi-calcolati')).data,
  })
}

export function CampoDialog({
  campo,
  onClose,
}: {
  campo: CampoCalcolato | null
  onClose: () => void
}) {
  const qc = useQueryClient()
  const { data: oggetti = [] } = useOggetti()
  const [scope, setScope] = useState<string>(campo?.oggettoCustomId ? `oggetto:${campo.oggettoCustomId}` : campo?.entita ?? 'Azienda')
  const entita = scope.startsWith('oggetto:') ? 'Azienda' : scope
  const oggettoCustomId = scope.startsWith('oggetto:') ? Number(scope.slice(8)) : null
  const [etichetta, setEtichetta] = useState(campo?.etichetta ?? '')
  const [chiave, setChiave] = useState(campo?.name ?? '')
  const [tipo, setTipo] = useState<string>(campo?.tipo ?? 'Testo')
  const [espressione, setEspressione] = useState(campo?.espressione ?? '')
  const [ordine, setOrdine] = useState(String(campo?.ordine ?? 100))
  const [visibile, setVisibile] = useState(campo?.visibileInLista ?? true)
  const [attivo, setAttivo] = useState(campo?.attivo ?? true)
  const [colore, setColore] = useState<string | null>(campo?.colore ?? null)
  const [coloreSeValore, setColoreSeValore] = useState(campo?.coloreSeValore ?? '')
  const [anteprima, setAnteprima] = useState<Anteprima | null>(null)
  const [aiuto, setAiuto] = useState(false)
  const [aiutoCampi, setAiutoCampi] = useState(false)
  const espressioneRef = useRef<HTMLTextAreaElement>(null)
  const { data: tuttiRiferimenti = [], isPending: catalogoInCarico } = useRiferimentiFormula(
    oggettoCustomId !== null ? { oggetto: oggettoCustomId } : (entita as 'Azienda' | 'Contatto')
  )
  // Il campo in modifica non può citare se stesso: lo escludo dall'aiuto.
  const riferimenti = tuttiRiferimenti.filter(
    (r) => r.key.toLowerCase() !== `custom.${chiave}`.toLowerCase()
  )
  const { data: funzioni } = useQuery({
    queryKey: ['campi-calcolati', 'funzioni'],
    queryFn: async () =>
      (await api.get<Aiuto>('/campi-calcolati/funzioni')).data,
    staleTime: Infinity,
  })
  const chiaveAuto = (s: string) =>
    s
      .toLowerCase()
      .normalize('NFD')
      .replace(/[\u0300-\u036f]/g, '')
      .replace(/[^a-z0-9]+/g, '_')
      .replace(/^_|_$/g, '')
      .slice(0, 64)
  const corpo = () => ({
    entita,
    oggettoCustomId,
    name: chiave,
    etichetta,
    tipo,
    espressione,
    ordine: Number(ordine),
    visibileInLista: visibile,
    attivo,
    colore,
    coloreSeValore: colore ? coloreSeValore.trim() || null : null,
  })
  const verifica = useMutation({
    mutationFn: async () =>
      (
        await api.post<{ anteprima: Anteprima | null }>(
          '/admin/campi-calcolati/valida',
          { ...corpo(), id: campo?.id ?? null }
        )
      ).data,
    onSuccess: (r) => {
      setAnteprima(r.anteprima)
      toast.success(
        r.anteprima
          ? 'Espressione valida'
          : 'Espressione valida (nessun record su cui provarla)'
      )
    },
    onError: (e) => {
      setAnteprima(null)
      toast.error(errorMessage(e))
    },
  })
  const salva = useMutation({
    mutationFn: async () =>
      campo
        ? conConfermaDipendenze((params) => api.put(`/admin/campi-calcolati/${campo.id}`, corpo(), { params }))
        : api.post('/admin/campi-calcolati', corpo()),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['campi-calcolati'] })
      qc.invalidateQueries({ queryKey: ['catalogo'] })
      qc.invalidateQueries({ queryKey: ['oggetto-cat'] })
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
      <DialogContent className='max-h-[90vh] overflow-y-auto sm:max-w-2xl'>
        <DialogHeader>
          <DialogTitle>
            {campo ? `Modifica ${campo.etichetta}` : 'Nuovo campo calcolato'}
          </DialogTitle>
          <DialogDescription>
            Il campo si calcola dalle formule su altri campi, quindi è in sola
            lettura: non si importa e non ha storico. I riferimenti si scrivono
            fra parentesi quadre, es.
            <code className='ms-1 rounded bg-muted px-1'>
              [fatturato] / [custom.dipendenti]
            </code>
            .
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-4 sm:grid-cols-2'>
          <div className='grid gap-1.5'>
            <Label htmlFor='cc-entita'>Entità</Label>
            <Select value={scope} onValueChange={setScope} disabled={!!campo}>
              <SelectTrigger id='cc-entita' className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='Azienda'>Azienda</SelectItem>
                <SelectItem value='Contatto'>Contatto</SelectItem>
                {oggetti.map((o) => <SelectItem key={o.id} value={`oggetto:${o.id}`}>{o.nome}</SelectItem>) }
              </SelectContent>
            </Select>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='cc-tipo'>Tipo del risultato</Label>
            <Select value={tipo} onValueChange={setTipo}>
              <SelectTrigger id='cc-tipo' className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {(
                  [
                    'Testo',
                    'TestoLungo',
                    'Numero',
                    'Data',
                    'Booleano',
                    'Url',
                  ] as const
                ).map((t) => (
                  <SelectItem key={t} value={t}>
                    {tipiCalcolato[t]}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='cc-etichetta'>Etichetta</Label>
            <Input
              id='cc-etichetta'
              value={etichetta}
              onChange={(e) => {
                setEtichetta(e.target.value)
                if (!campo) setChiave(chiaveAuto(e.target.value))
              }}
              required
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='cc-chiave'>Developer Name</Label>
            <Input
              id='cc-chiave'
              value={chiave}
              onChange={(e) => setChiave(chiaveAuto(e.target.value))}
              disabled={!!campo}
              className='font-mono'
            />
          </div>
          <div className='grid gap-1.5 sm:col-span-2'>
            <div className='flex flex-wrap items-center justify-between gap-2'>
              <Label htmlFor='cc-espressione'>Espressione</Label>
              <div className='flex items-center gap-4'>
                <Button
                  variant='link'
                  size='sm'
                  className='h-auto p-0'
                  onClick={() => setAiutoCampi((v) => !v)}
                  aria-expanded={aiutoCampi}
                >
                  <Braces className='size-4' />
                  Campi utilizzabili
                </Button>
                <Button
                  variant='link'
                  size='sm'
                  className='h-auto p-0'
                  onClick={() => setAiuto((v) => !v)}
                  aria-expanded={aiuto}
                >
                  <CircleHelp className='size-4' />
                  Funzioni disponibili
                </Button>
              </div>
            </div>
            <Textarea
              id='cc-espressione'
              ref={espressioneRef}
              rows={3}
              value={espressione}
              onChange={(e) => setEspressione(e.target.value)}
              className='font-mono text-sm'
              placeholder='IF(ISBLANK([custom.dipendenti]); ""; [fatturato] / [custom.dipendenti])'
            />
            {aiutoCampi && (
              <AiutoFormula
                riferimenti={riferimenti}
                isLoading={catalogoInCarico}
                onInserisci={(k) =>
                  inserisciAlCursore(espressioneRef.current, espressione, k, setEspressione)
                }
              />
            )}
          </div>
        </div>
        {aiuto && funzioni && (
          <div className='grid gap-2 rounded-md border bg-muted/40 p-3 text-sm'>
            <p className='text-muted-foreground'>
              Operatori:{' '}
              <code>+ - * / ^ &amp; = &lt;&gt; &lt; &lt;= &gt; &gt;=</code>,
              valori <code>TRUE</code>/<code>FALSE</code>, testo fra virgolette
              doppie. Il separatore degli argomenti può essere <code>;</code> o{' '}
              <code>,</code>; i decimali si scrivono con il punto.
            </p>
            <ul className='grid gap-1 sm:grid-cols-2'>
              {funzioni.funzioni.map((f) => (
                <li key={f.nome}>
                  <code className='font-mono text-xs'>{f.firma}</code>{' '}
                  <span className='text-muted-foreground'>
                    — {f.descrizione}
                  </span>
                </li>
              ))}
            </ul>
            <p className='text-muted-foreground'>
              Non supportate in questa versione:{' '}
              {funzioni.nonSupportate.slice(0, 10).join(', ')} e le altre
              funzioni che aggregano o cercano in interi intervalli.
            </p>
            <div className='flex flex-wrap gap-2'>
              {funzioni.esempi
                .filter((e) => e.entita === entita)
                .map((e) => (
                  <Button
                    key={e.titolo}
                    variant='outline'
                    size='sm'
                    onClick={() => {
                      setEtichetta(e.titolo)
                      setChiave(chiaveAuto(e.titolo))
                      setTipo(e.tipo)
                      setEspressione(e.espressione)
                    }}
                  >
                    {e.titolo}
                  </Button>
                ))}
            </div>
          </div>
        )}
        <div className='grid gap-4 sm:grid-cols-2'>
          <div className='grid gap-1.5'>
            <Label htmlFor='cc-ordine'>Ordine</Label>
            <Input
              id='cc-ordine'
              type='number'
              value={ordine}
              onChange={(e) => setOrdine(e.target.value)}
            />
          </div>
          <div className='flex items-end gap-6'>
            <div className='flex items-center gap-2'>
              <Switch
                id='cc-visibile'
                checked={visibile}
                onCheckedChange={setVisibile}
              />
              <Label htmlFor='cc-visibile'>In lista</Label>
            </div>
            <div className='flex items-center gap-2'>
              <Switch
                id='cc-attivo'
                checked={attivo}
                onCheckedChange={setAttivo}
              />
              <Label htmlFor='cc-attivo'>Attivo</Label>
            </div>
          </div>
        </div>
        <div className='grid gap-1.5'>
          <Label htmlFor='cc-colore'>Colore</Label>
          <SelettoreColoreEvidenza id='cc-colore' value={colore} onChange={setColore} />
          <p className='text-xs text-muted-foreground'>Colora i valori del campo nelle liste. Predefinito = aspetto standard.</p>
        </div>
        {colore && (
          <div className='grid gap-1.5'>
            <Label htmlFor='cc-colore-se'>Colora solo il valore</Label>
            <Input
              id='cc-colore-se'
              value={coloreSeValore}
              onChange={(e) => setColoreSeValore(e.target.value)}
              placeholder='Vuoto = tutti i valori'
            />
            <p className='text-xs text-muted-foreground'>Se compilato, il colore si applica solo ai valori uguali a questo testo (senza distinguere maiuscole).</p>
          </div>
        )}
        {anteprima && (
          <Alert>
            <AlertDescription>
              Sul record più recente —{' '}
              <span className='font-medium'>{anteprima.record}</span> — il
              valore è{' '}
              <span className='font-mono'>
                {anteprima.valore === null || anteprima.valore === ''
                  ? '(vuoto)'
                  : (anteprima.tipo === 'Data' || anteprima.tipo === 'DataOra') &&
                      typeof anteprima.valore === 'string'
                    ? formatDataOra(anteprima.valore.replace(' ', 'T'))
                    : String(anteprima.valore)}
              </span>
              .
            </AlertDescription>
          </Alert>
        )}
        <DialogFooter className='gap-2'>
          <Button
            variant='outline'
            onClick={() => verifica.mutate()}
            disabled={!espressione.trim() || verifica.isPending}
          >
            Verifica
          </Button>
          <Button
            onClick={() => salva.mutate()}
            disabled={
              !etichetta.trim() ||
              !chiave ||
              !espressione.trim() ||
              salva.isPending
            }
          >
            Salva
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

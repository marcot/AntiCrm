import { useMemo, useRef, useState, type ReactNode } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import {
  AlertTriangle,
  ArrowLeft,
  ArrowRight,
  Braces,
  CheckCircle2,
  Download,
  FileUp,
  Loader2,
  Save,
  Sigma,
  Trash2,
  Undo2,
  WandSparkles,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe } from '@/stores/auth-store'
import {
  api,
  errorMessage,
  type Colonna,
  type Entita,
  type TipoColonna,
} from '@/lib/api'
import { formatNumero } from '@/lib/format'
import { scaricaBlob } from '@/features/entita/export'
import { cn } from '@/lib/utils'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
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
import { RadioGroup, RadioGroupItem } from '@/components/ui/radio-group'
import {
  Select,
  SelectContent,
  SelectGroup,
  SelectItem,
  SelectLabel,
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
import { AzioniArricchimento } from '@/features/arricchimento/azioni'
import {
  AiutoFormula,
  inserisciAlCursore,
  useRiferimentiFormula,
} from '@/features/entita/aiuto-formula'
import { tipiCalcolato } from '@/features/entita/tipi-calcolato'
import {
  etichetteModalita,
  useModelli,
  useTarget,
  type Anteprima,
  type FormulaTradotta,
  type ImportConfig,
  type Lotto,
  type Mapping,
  type Modalita,
  type Trasformazione,
  type Upload,
} from './api'
import { LottoDettaglio } from './lotto'

const IGNORA = '__ignora__'
const CALCOLATO = '__calcolato__'
const passi = ['File', 'Colonne', 'Opzioni', 'Anteprima', 'Fatto'] as const

/** Colonna con formula del foglio che sta diventando un campo calcolato. */
type BozzaFormula = {
  entita: Entita
  chiave: string
  etichetta: string
  tipo: TipoColonna
  espressione: string
  visibileInLista: boolean
  formula: string | null
  errore: string | null
  manuale: boolean
}

/** Azioni di uno step: in alto e in basso, perché la tabella del mapping può essere molto lunga. */
function BarraAzioni({
  indietro,
  etichetta,
  titolo,
  disabilitato,
  inCorso,
  onIndietro,
  onAvanti,
  extra,
  inAlto,
}: {
  indietro: string
  etichetta: ReactNode
  titolo?: string
  disabilitato: boolean
  inCorso?: boolean
  onIndietro: () => void
  onAvanti: () => void
  extra?: ReactNode
  inAlto?: boolean
}) {
  return (
    <div
      className={cn(
        'flex flex-wrap items-center justify-between gap-2',
        inAlto && 'border-b pb-3'
      )}
    >
      <Button variant='ghost' onClick={onIndietro}>
        <ArrowLeft />
        {indietro}
      </Button>
      <div className='flex gap-2'>
        {extra}
        <Button disabled={disabilitato} onClick={onAvanti} title={titolo}>
          {inCorso ? <Loader2 className='animate-spin' /> : <ArrowRight />}
          {etichetta}
        </Button>
      </div>
    </div>
  )
}

const chiaveAuto = (s: string) =>
  s
    .toLowerCase()
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '_')
    .replace(/^_|_$/g, '')
    .slice(0, 64)

const bozzaVuota = (nome: string, entita: Entita): BozzaFormula => ({
  entita,
  chiave: chiaveAuto(nome),
  etichetta: nome.trim(),
  tipo: 'Numero',
  espressione: '',
  visibileInLista: false,
  formula: null,
  errore: null,
  manuale: false,
})

/**
 * La bozza di campo calcolato dentro la griglia del mapping: qui si scrive la formula
 * quando la traduzione automatica fallisce. Offre l'elenco dei campi citabili (catalogo
 * dell'entità + le altre bozze) e la verifica dell'espressione senza salvare niente.
 */
function BozzaFormulaCard({
  colonna,
  bozza,
  altre,
  onModifica,
  onTraduci,
  onRimuovi,
}: {
  colonna: { indice: number; nome: string; formula: string | null }
  bozza: BozzaFormula
  altre: { chiave: string; etichetta: string }[]
  onModifica: (patch: Partial<BozzaFormula>) => void
  onTraduci: (entita: Entita) => void
  onRimuovi: () => void
}) {
  const espressioneRef = useRef<HTMLTextAreaElement>(null)
  const [mostraCampi, setMostraCampi] = useState(false)
  const { data: cat = [], isPending: catInCarico } = useRiferimentiFormula(
    bozza.entita
  )
  // Il catalogo dell'entità più le altre bozze dell'import (si possono citare fra loro):
  // il campo stesso non può citare se stesso.
  const riferimenti = useMemo(
    () =>
      [
        ...cat,
        ...altre.map((d): Colonna => ({
          key: `custom.${d.chiave}`,
          label: `${d.etichetta} (bozza dell'import)`,
          tipo: 'Testo',
          gruppo: 'Bozze dell’import',
          defaultVisibile: false,
          opzioni: null,
          operatori: [],
        })),
      ].filter(
        (r) => r.key.toLowerCase() !== `custom.${bozza.chiave}`.toLowerCase()
      ),
    [cat, altre, bozza.chiave]
  )
  type EsitoVerifica = { valida: boolean; messaggio: string }
  const [esito, setEsito] = useState<EsitoVerifica | null>(null)
  const verifica = useMutation({
    mutationFn: async () =>
      (
        await api.post<{
          anteprima: { record: string; valore: unknown } | null
        }>('/campi-calcolati/compila', {
          entita: bozza.entita,
          tipo: bozza.tipo,
          espressione: bozza.espressione,
        })
      ).data,
    onSuccess: (r) =>
      setEsito(
        r.anteprima
          ? {
              valida: true,
              messaggio: `Valida: su ${r.anteprima.record} vale ${
                r.anteprima.valore === null || r.anteprima.valore === ''
                  ? '(vuoto)'
                  : String(r.anteprima.valore)
              }`,
            }
          : {
              valida: true,
              messaggio: 'Formula valida (nessun record su cui provarla)',
            }
      ),
    onError: (e) => setEsito({ valida: false, messaggio: errorMessage(e) }),
  })

  return (
    <div className='grid gap-2 rounded-md border bg-muted/40 p-2'>
      {colonna.formula && (
        <p className='font-mono text-xs text-muted-foreground'>
          formula nel foglio:{' '}
          <span className='text-foreground'>{colonna.formula}</span>
        </p>
      )}
      <div className='flex flex-wrap gap-2'>
        <Select
          value={bozza.entita}
          onValueChange={(v) => onTraduci(v as Entita)}
        >
          <SelectTrigger
            className='w-32'
            aria-label={`Entità del campo calcolato per ${colonna.nome}`}
          >
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value='Azienda'>Azienda</SelectItem>
            <SelectItem value='Contatto'>Contatto</SelectItem>
          </SelectContent>
        </Select>
        <Select
          value={bozza.tipo}
          onValueChange={(v) => onModifica({ tipo: v as TipoColonna })}
        >
          <SelectTrigger
            className='w-36'
            aria-label={`Tipo del campo calcolato per ${colonna.nome}`}
          >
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
        <Input
          className='w-56'
          aria-label={`Etichetta del campo calcolato per ${colonna.nome}`}
          value={bozza.etichetta}
          onChange={(e) =>
            onModifica({
              etichetta: e.target.value,
              chiave: chiaveAuto(e.target.value),
            })
          }
        />
      </div>
      <Textarea
        ref={espressioneRef}
        rows={2}
        className='font-mono text-xs'
        aria-label={`Espressione del campo calcolato per ${colonna.nome}`}
        placeholder='IF(ISBLANK([custom.dipendenti]); ""; [fatturato] / [custom.dipendenti])'
        value={bozza.espressione}
        onChange={(e) => onModifica({ espressione: e.target.value })}
      />
      {mostraCampi && (
        <AiutoFormula
          riferimenti={riferimenti}
          isLoading={catInCarico}
          onInserisci={(k) =>
            inserisciAlCursore(
              espressioneRef.current,
              bozza.espressione,
              k,
              (v) => onModifica({ espressione: v })
            )
          }
        />
      )}
      {bozza.errore && (
        <p className='text-xs text-destructive'>{bozza.errore}</p>
      )}
      {esito && (
        <p
          className={cn(
            'text-xs',
            esito.valida ? 'text-muted-foreground' : 'text-destructive'
          )}
        >
          {esito.messaggio}
        </p>
      )}
      <div className='flex flex-wrap items-center gap-2 text-xs text-muted-foreground'>
        <span className='font-mono'>custom.{bozza.chiave}</span>
        <Button
          variant='link'
          size='sm'
          className='h-auto p-0'
          onClick={() => setMostraCampi((v) => !v)}
          aria-expanded={mostraCampi}
        >
          <Braces className='size-3.5' /> Campi utilizzabili
        </Button>
        <Button
          variant='link'
          size='sm'
          className='h-auto p-0'
          disabled={!bozza.espressione.trim() || verifica.isPending}
          onClick={() => verifica.mutate()}
        >
          <CheckCircle2 className='size-3.5' /> Verifica
        </Button>
        <Button
          variant='link'
          size='sm'
          className='h-auto p-0'
          onClick={() => onTraduci(bozza.entita)}
        >
          Ricalcola dalla formula
        </Button>
        <Button
          variant='link'
          size='sm'
          className='h-auto p-0 text-destructive'
          onClick={onRimuovi}
        >
          <Trash2 className='size-3.5' /> Non crearlo
        </Button>
      </div>
    </div>
  )
}

export function ImportWizard() {
  const qc = useQueryClient()
  const me = useMe()
  const { data: target = [] } = useTarget()
  const { data: modelli = [] } = useModelli()
  const [passo, setPasso] = useState(0)
  const scaricaTemplate = async () => {
    try {
      const r = await api.get('/import/template.xlsx', { responseType: 'blob' })
      scaricaBlob(r.data as Blob, 'template-import-anticrm.xlsx')
    } catch (e) {
      toast.error(errorMessage(e))
    }
  }
  const [upload, setUpload] = useState<Upload | null>(null)
  const [foglio, setFoglio] = useState<string | null>(null)
  const [anteprima, setAnteprima] = useState<Anteprima | null>(null)
  // Più destinazioni per colonna: mapping[indice] = target[]
  const [mapping, setMapping] = useState<Record<number, string[]>>({})
  const [trasf, setTrasf] = useState<Record<number, Trasformazione>>({})
  const [chiave, setChiave] = useState('partitaIva')
  const [modalita, setModalita] = useState<Modalita>('Upsert')
  const [svuota, setSvuota] = useState(false)
  // Cella vuota per colonna: true svuota il campo, false lo lascia. Assente = come da opzioni generali.
  const [svuotaVuoti, setSvuotaVuoti] = useState<Record<number, boolean>>({})
  // Valore non vuoto per colonna: true sovrascrive, false lascia un valore CRM esistente.
  const [sovrascriviValorizzato, setSovrascriviValorizzato] = useState<
    Record<number, boolean>
  >({})
  const [creaQualifiche, setCreaQualifiche] = useState(false)
  const [lotto, setLotto] = useState<Lotto | null>(null)
  const [trasfAperta, setTrasfAperta] = useState<number | null>(null)
  const [salvaModello, setSalvaModello] = useState(false)
  // Colonne con formula trasformate in campi calcolati
  const [calcolati, setCalcolati] = useState<Record<number, BozzaFormula>>({})
  const [traduzioniPending, setTraduzioniPending] = useState<
    Record<number, boolean>
  >({})
  const traduzioneCorrente = useRef<Record<number, number>>({})

  const gruppi = useMemo(() => {
    const m = new Map<string, typeof target>()
    for (const t of target) m.set(t.gruppo, [...(m.get(t.gruppo) ?? []), t])
    return [...m.entries()]
  }, [target])

  const mappingLista: Mapping[] = Object.entries(mapping).flatMap(([c, ts]) =>
    ts.map((t) => ({ colonna: Number(c), target: t }))
  )
  const targetUsati = new Set(mappingLista.map((m) => m.target))

  // Una bozza senza espressione (formula non traducibile o cancellata) bloccherebbe l'anteprima:
  // lo diciamo subito nel passo delle colonne, con l'elenco di cosa completare.
  const bozzeSenzaEspressione = Object.entries(calcolati)
    .filter(
      ([colonna, b]) =>
        !traduzioniPending[Number(colonna)] && !b.espressione.trim()
    )
    .map(([, b]) => b)
  const formuleInCorso = Object.values(traduzioniPending).some(Boolean)
  const chiaviPossibili = [
    { key: 'partitaIva', label: 'Partita IVA', target: 'azienda.partitaIva' },
    { key: 'crmKey', label: 'Chiave CRM', target: 'azienda.crmKey' },
    ...target
      .filter((t) => t.key.startsWith('azienda.chiave.'))
      .map((t) => ({ key: t.key.slice(8), label: t.label, target: t.key })),
  ].filter((k) => targetUsati.has(k.target))
  // La colonna della chiave di corrispondenza non si svuota mai: senza chiave la riga non trova il record.
  const targetChiave = chiaviPossibili.find((k) => k.key === chiave)?.target

  const sceltaCelleVuote = (
    colonna: number,
    targets: string[]
  ): 'predefinito' | 'lascia' | 'svuota' => {
    if (targetChiave && targets.includes(targetChiave)) return 'lascia'
    const v = svuotaVuoti[colonna]
    return v === undefined ? 'predefinito' : v ? 'svuota' : 'lascia'
  }

  const sceltaSovrascrittura = (colonna: number): 'sempre' | 'soloVuoto' =>
    sovrascriviValorizzato[colonna] === false ? 'soloVuoto' : 'sempre'

  const caricaFile = useMutation({
    mutationFn: async (file: File) => {
      const form = new FormData()
      form.append('file', file)
      return (await api.post<Upload>('/import/upload', form)).data
    },
    onSuccess: (u) => {
      setUpload(u)
      setFoglio(
        u.fogli.length === 1
          ? u.fogli[0]!.nome
          : (u.fogli.find((f) => f.righe > 0)?.nome ?? u.fogli[0]?.nome ?? null)
      )
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const leggi = useMutation({
    mutationFn: async () =>
      (
        await api.post<Anteprima>('/import/anteprima', {
          fileId: upload!.fileId,
          foglio: upload!.fogli.length > 1 ? foglio : null,
        })
      ).data,
    onSuccess: (a) => {
      setAnteprima(a)
      const m: Record<number, string[]> = {}
      for (const c of a.colonne) if (c.suggerito) m[c.indice] = [c.suggerito]
      setMapping(m)
      setTrasf({})
      setSvuotaVuoti({})
      setSovrascriviValorizzato({})
      for (const i of Object.keys(traduzioneCorrente.current))
        traduzioneCorrente.current[Number(i)]++
      setTraduzioniPending({})
      setCalcolati({})
      setPasso(1)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  // Solo le colonne ancora associate a un campo: le altre non hanno celle da trattare.
  const celleVuoteMappate = (): Record<number, boolean> =>
    Object.fromEntries(
      Object.entries(svuotaVuoti).filter(
        ([i]) => (mapping[Number(i)] ?? []).length > 0
      )
    )

  const sovrascritturaMappata = (): Record<number, boolean> =>
    Object.fromEntries(
      Object.entries(sovrascriviValorizzato).filter(
        ([i]) => (mapping[Number(i)] ?? []).length > 0
      )
    )

  const config = (): ImportConfig => ({
    fileId: upload!.fileId,
    nomeFile: upload!.nome,
    foglio: upload!.fogli.length > 1 ? foglio : null,
    mapping: mappingLista,
    trasformazioni: Object.values(trasf),
    chiave,
    modalita,
    svuotaCelleVuote: svuota,
    svuotaVuotiPerColonna: celleVuoteMappate(),
    sovrascriviSeValorizzatoPerColonna: sovrascritturaMappata(),
    creaQualifiche,
    calcolati: Object.entries(calcolati).map(([colonna, b]) => ({
      colonna: Number(colonna),
      entita: b.entita,
      chiave: b.chiave,
      etichetta: b.etichetta,
      tipo: b.tipo,
      espressione: b.espressione,
      visibileInLista: b.visibileInLista,
    })),
  })

  // Un campo calcolato non è una destinazione di import: i suoi riferimenti dipendono dalle ALTRE
  // colonne mappate. Usa uno snapshot del mapping e scarta le risposte arrivate fuori ordine.
  const traduciFormula = async (
    colonna: number,
    entita: Entita,
    mappingCorrente: Record<number, string[]> = mapping,
    bozze: Record<number, BozzaFormula> = calcolati
  ) => {
    if (!upload) return
    const richiesta = (traduzioneCorrente.current[colonna] ?? 0) + 1
    traduzioneCorrente.current[colonna] = richiesta
    setTraduzioniPending((p) => ({ ...p, [colonna]: true }))
    try {
      const mappati: Mapping[] = Object.entries(mappingCorrente).flatMap(
        ([i, ts]) => ts.map((target) => ({ colonna: Number(i), target }))
      )
      // Le altre colonne con formula sono riferimenti validi, pur non essendo destinazioni
      // di import. Le passiamo solo al traduttore, mai nella configurazione dell'import.
      for (const [i, bozza] of Object.entries(bozze))
        if (Number(i) !== colonna && bozza.entita === entita && bozza.chiave)
          mappati.push({
            colonna: Number(i),
            target: `${entita.toLowerCase()}.custom.${bozza.chiave}`,
          })
      const t = (
        await api.post<FormulaTradotta>('/import/formula', {
          fileId: upload.fileId,
          foglio: upload.fogli.length > 1 ? foglio : null,
          colonna,
          mapping: mappati,
          entita,
        })
      ).data
      if (traduzioneCorrente.current[colonna] !== richiesta) return
      // La formula cita campi dell'altra entità (es. le colonne del Contatto in un campo Azienda):
      // il campo calcolato può esistere solo sull'entità suggerita, quindi la imposto e ritraduce.
      // L'entità resta poi modificabile a mano dall'utente.
      const suggerita = t.entitaSuggerita
      if (suggerita && suggerita !== entita && !bozze[colonna]?.manuale) {
        setCalcolati((current) =>
          current[colonna]
            ? {
                ...current,
                [colonna]: { ...current[colonna], entita: suggerita },
              }
            : current
        )
        void traduciFormula(colonna, suggerita, mappingCorrente, bozze)
        return
      }
      setCalcolati((current) => {
        const bozza = current[colonna]
        if (!bozza || bozza.entita !== entita || bozza.manuale) return current
        return {
          ...current,
          [colonna]: {
            ...bozza,
            formula: t.formula,
            espressione: t.espressione ?? '',
            errore: t.errore,
          },
        }
      })
    } catch (e) {
      if (traduzioneCorrente.current[colonna] === richiesta) {
        setCalcolati((current) =>
          current[colonna] && !current[colonna].manuale
            ? {
                ...current,
                [colonna]: { ...current[colonna], errore: errorMessage(e) },
              }
            : current
        )
      }
    } finally {
      if (traduzioneCorrente.current[colonna] === richiesta)
        setTraduzioniPending((p) => ({ ...p, [colonna]: false }))
    }
  }

  const ricalcolaDaMapping = (
    nuovo: Record<number, string[]>,
    escludi?: number,
    bozze: Record<number, BozzaFormula> = calcolati
  ) => {
    const automatiche = Object.entries(bozze).filter(
      ([i, b]) => Number(i) !== escludi && !b.manuale
    )
    if (!automatiche.length) return
    setCalcolati((current) => {
      const next = { ...current }
      for (const [i] of automatiche)
        if (next[Number(i)] && !next[Number(i)].manuale)
          next[Number(i)] = {
            ...next[Number(i)],
            espressione: '',
            errore: null,
          }
      return next
    })
    for (const [i, b] of automatiche)
      void traduciFormula(Number(i), b.entita, nuovo, bozze)
  }

  const modificaCalcolato = (colonna: number, patch: Partial<BozzaFormula>) =>
    setCalcolati((current) => ({
      ...current,
      [colonna]: {
        ...current[colonna]!,
        ...patch,
        ...('espressione' in patch ? { manuale: true, errore: null } : {}),
      },
    }))

  // Dal passo delle colonne a quello delle opzioni: la chiave di corrispondenza si sceglie fra quelle mappate.
  const continuaDalleColonne = () => {
    if (!chiaviPossibili.some((k) => k.key === chiave) && chiaviPossibili[0])
      setChiave(chiaviPossibili[0].key)
    setPasso(2)
  }

  // Imposta tutte le colonne su «Ignora la colonna»: azzera anche i campi calcolati e le sostituzioni.
  const ignoraTutteLeColonne = () => {
    for (const i of Object.keys(traduzioneCorrente.current))
      traduzioneCorrente.current[Number(i)]++
    setTraduzioniPending({})
    setCalcolati({})
    setTrasf({})
    setMapping({})
  }

  const bottoneIgnoraTutte = (
    <Button
      variant='outline'
      onClick={ignoraTutteLeColonne}
      disabled={
        mappingLista.length === 0 && Object.keys(calcolati).length === 0
      }
    >
      Ignora tutte le colonne
    </Button>
  )

  const analizza = useMutation({
    mutationFn: async () =>
      (await api.post<Lotto>('/import/analizza', config())).data,
    onSuccess: (l) => {
      setLotto(l)
      setPasso(3)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const applica = useMutation({
    mutationFn: async () =>
      (await api.post<Lotto>(`/import/${lotto!.id}/applica`)).data,
    onSuccess: (l) => {
      setLotto(l)
      setPasso(4)
      qc.invalidateQueries({ queryKey: ['lista'] })
      qc.invalidateQueries({ queryKey: ['import', 'lotti'] })
      toast.success('Import applicato')
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const annulla = useMutation({
    mutationFn: async () => api.post(`/import/${lotto!.id}/annulla`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['import', 'lotti'] })
      ricomincia()
    },
  })

  const ricomincia = () => {
    setPasso(0)
    setUpload(null)
    setAnteprima(null)
    setMapping({})
    setTrasf({})
    setSvuotaVuoti({})
    setSovrascriviValorizzato({})
    for (const i of Object.keys(traduzioneCorrente.current))
      traduzioneCorrente.current[Number(i)]++
    setTraduzioniPending({})
    setCalcolati({})
    setLotto(null)
  }

  const applicaModello = (id: string) => {
    const m = modelli.find((x) => String(x.id) === id)
    if (!m || !anteprima) return
    const perNome = new Map(
      anteprima.colonne.map((c) => [c.nome.trim().toLowerCase(), c.indice])
    )
    const nuovo: Record<number, string[]> = {}
    for (const x of m.definizione.mapping) {
      const i = perNome.get(x.nome.trim().toLowerCase())
      if (i !== undefined) nuovo[i] = [...(nuovo[i] ?? []), x.target]
    }
    const nt: Record<number, Trasformazione> = {}
    for (const t of m.definizione.trasformazioni ?? []) {
      const i = perNome.get(t.nome.trim().toLowerCase())
      if (i !== undefined)
        nt[i] = { colonna: i, mappa: t.mappa, altriVuoti: t.altriVuoti }
    }
    for (const i of Object.keys(calcolati)) delete nuovo[Number(i)]
    setMapping(nuovo)
    ricalcolaDaMapping(nuovo)
    for (const i of Object.keys(calcolati)) delete nt[Number(i)]
    setTrasf(nt)
    const nv: Record<number, boolean> = {}
    for (const x of m.definizione.celleVuote ?? []) {
      const i = perNome.get(x.nome.trim().toLowerCase())
      if (i !== undefined) nv[i] = x.svuota
    }
    setSvuotaVuoti(nv)
    const ns: Record<number, boolean> = {}
    for (const x of m.definizione.sovrascrittura ?? []) {
      const i = perNome.get(x.nome.trim().toLowerCase())
      if (i !== undefined) ns[i] = x.sovrascrivi
    }
    setSovrascriviValorizzato(ns)
    if (m.definizione.chiave) setChiave(m.definizione.chiave)
    if (m.definizione.modalita) setModalita(m.definizione.modalita)
    toast.success(`Modello "${m.nome}" applicato`)
  }

  return (
    <div className='grid gap-4'>
      <ol className='flex flex-wrap gap-2' aria-label="Passi dell'import">
        {passi.map((p, i) => (
          <li
            key={p}
            aria-current={i === passo ? 'step' : undefined}
            className={cn(
              'flex items-center gap-2 rounded-full border px-3 py-1 text-sm',
              i === passo
                ? 'border-primary bg-primary text-primary-foreground'
                : i < passo
                  ? 'bg-muted'
                  : 'text-muted-foreground'
            )}
          >
            <span className='tabular-nums'>{i + 1}</span> {p}
          </li>
        ))}
      </ol>

      {passo === 0 && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2>Scegli il file</h2>
            </CardTitle>
            <CardDescription>
              Excel (.xlsx) o CSV. Le formule vengono lette con il valore
              calcolato.{' '}
              <Button
                type='button'
                variant='link'
                className='h-auto p-0 align-baseline'
                onClick={scaricaTemplate}
              >
                <Download /> Scarica il template Excel
              </Button>
            </CardDescription>
          </CardHeader>
          <CardContent className='grid gap-4'>
            <div className='grid gap-1.5'>
              <Label htmlFor='import-file'>File</Label>
              <Input
                id='import-file'
                type='file'
                accept='.xlsx,.xlsm,.csv,.txt'
                onChange={(e) => {
                  const f = e.target.files?.[0]
                  if (f) caricaFile.mutate(f)
                }}
              />
            </div>
            {caricaFile.isPending && (
              <p className='flex items-center gap-2 text-sm' role='status'>
                <Loader2 className='size-4 animate-spin' /> Caricamento…
              </p>
            )}
            {upload && upload.fogli.length > 1 && (
              <div className='grid gap-1.5'>
                <Label htmlFor='import-foglio'>Foglio</Label>
                <Select value={foglio ?? ''} onValueChange={setFoglio}>
                  <SelectTrigger id='import-foglio' className='w-80'>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    {upload.fogli.map((f) => (
                      <SelectItem key={f.nome} value={f.nome}>
                        {f.nome} ({formatNumero(f.righe)} righe)
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
            )}
            <div>
              <Button
                disabled={!upload || leggi.isPending}
                onClick={() => leggi.mutate()}
              >
                {leggi.isPending ? (
                  <Loader2 className='animate-spin' />
                ) : (
                  <ArrowRight />
                )}
                Continua
              </Button>
            </div>
          </CardContent>
        </Card>
      )}

      {passo === 1 && anteprima && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2>Associa le colonne</h2>
            </CardTitle>
            <CardDescription>
              {formatNumero(anteprima.righe)} righe. Le associazioni sono
              proposte in base al nome della colonna: controllale. Una colonna
              può alimentare più campi.
            </CardDescription>
          </CardHeader>
          <CardContent className='grid gap-4'>
            <BarraAzioni
              inAlto
              indietro='Indietro'
              etichetta='Continua'
              disabilitato={
                mappingLista.length === 0 ||
                bozzeSenzaEspressione.length > 0 ||
                formuleInCorso
              }
              onIndietro={() => setPasso(0)}
              onAvanti={continuaDalleColonne}
              extra={bottoneIgnoraTutte}
            />
            {modelli.length > 0 && (
              <div className='flex flex-wrap items-end gap-2'>
                <div className='grid gap-1.5'>
                  <Label htmlFor='import-modello'>
                    Applica un modello salvato
                  </Label>
                  <Select onValueChange={applicaModello}>
                    <SelectTrigger id='import-modello' className='w-72'>
                      <SelectValue placeholder='Scegli un modello…' />
                    </SelectTrigger>
                    <SelectContent>
                      {modelli.map((m) => (
                        <SelectItem key={m.id} value={String(m.id)}>
                          {m.nome}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                </div>
              </div>
            )}
            <div className='overflow-x-auto rounded-md border'>
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead scope='col'>Colonna del file</TableHead>
                    <TableHead scope='col'>Esempi</TableHead>
                    <TableHead scope='col'>Campo del CRM</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {anteprima.colonne.map((c) => {
                    const ts = mapping[c.indice] ?? []
                    return (
                      <TableRow key={c.indice}>
                        <TableCell className='max-w-56 align-top whitespace-normal'>
                          <span
                            className='me-2 font-mono text-xs text-muted-foreground'
                            title={`Colonna ${c.lettera} del foglio`}
                          >
                            {c.lettera}
                          </span>
                          <span className='font-medium'>{c.nome}</span>
                          {c.soloFormule && (
                            <Badge variant='outline' className='ms-2'>
                              solo formule
                            </Badge>
                          )}
                        </TableCell>
                        <TableCell className='max-w-64 align-top text-sm whitespace-normal text-muted-foreground'>
                          <span className='line-clamp-3'>
                            {c.esempi.join(' · ') || '—'}
                          </span>
                        </TableCell>
                        <TableCell className='grid gap-2 align-top'>
                          {[...ts, '']
                            .map((t, j) => (
                              <Select
                                key={j}
                                value={
                                  j === 0 && calcolati[c.indice]
                                    ? CALCOLATO
                                    : t || (j === 0 ? IGNORA : '')
                                }
                                onValueChange={(v) => {
                                  if (v === CALCOLATO) return
                                  const bozze = { ...calcolati }
                                  if (bozze[c.indice]) {
                                    traduzioneCorrente.current[c.indice] =
                                      (traduzioneCorrente.current[c.indice] ??
                                        0) + 1
                                    setTraduzioniPending((p) => ({
                                      ...p,
                                      [c.indice]: false,
                                    }))
                                    delete bozze[c.indice]
                                    setCalcolati(bozze)
                                  }
                                  const nuovi = [...ts]
                                  if (v === IGNORA) nuovi.splice(j, 1)
                                  else nuovi[j] = v
                                  const next = {
                                    ...mapping,
                                    [c.indice]: [
                                      ...new Set(nuovi.filter(Boolean)),
                                    ],
                                  }
                                  setMapping(next)
                                  ricalcolaDaMapping(next, undefined, bozze)
                                }}
                              >
                                <SelectTrigger
                                  className={cn(
                                    'w-72',
                                    !t &&
                                      j > 0 &&
                                      'border-dashed text-muted-foreground'
                                  )}
                                  aria-label={`Campo per la colonna ${c.nome}${j > 0 ? ` (destinazione ${j + 1})` : ''}`}
                                >
                                  <SelectValue
                                    placeholder={
                                      j === 0
                                        ? 'Ignora'
                                        : '+ altra destinazione'
                                    }
                                  />
                                </SelectTrigger>
                                <SelectContent>
                                  {j === 0 && calcolati[c.indice] && (
                                    <SelectItem value={CALCOLATO}>
                                      Campo calcolato:{' '}
                                      {calcolati[c.indice]!.etichetta}
                                    </SelectItem>
                                  )}
                                  <SelectItem value={IGNORA}>
                                    {j === 0 ? 'Ignora la colonna' : 'Rimuovi'}
                                  </SelectItem>
                                  {gruppi.map(([g, items]) => (
                                    <SelectGroup key={g}>
                                      <SelectLabel>{g}</SelectLabel>
                                      {items.map((x) => (
                                        <SelectItem
                                          key={x.key}
                                          value={x.key}
                                          disabled={
                                            targetUsati.has(x.key) &&
                                            x.key !== t
                                          }
                                        >
                                          {x.label}
                                        </SelectItem>
                                      ))}
                                    </SelectGroup>
                                  ))}
                                </SelectContent>
                              </Select>
                            ))
                            .slice(0, ts.length === 0 ? 1 : ts.length + 1)}
                          {ts.length > 0 && (
                            <Button
                              variant='link'
                              size='sm'
                              className='h-auto justify-start p-0'
                              onClick={() => setTrasfAperta(c.indice)}
                            >
                              <WandSparkles className='size-3.5' />
                              {trasf[c.indice]
                                ? `Sostituzione valori (${Object.keys(trasf[c.indice]!.mappa).length})`
                                : 'Sostituisci valori…'}
                            </Button>
                          )}
                          {ts.length > 0 && (
                            <div className='grid gap-1'>
                              <Select
                                value={sceltaCelleVuote(c.indice, ts)}
                                onValueChange={(v) =>
                                  setSvuotaVuoti((current) => {
                                    const next = { ...current }
                                    if (v === 'predefinito')
                                      delete next[c.indice]
                                    else next[c.indice] = v === 'svuota'
                                    return next
                                  })
                                }
                              >
                                <SelectTrigger
                                  className='w-72'
                                  aria-label={`Celle vuote della colonna ${c.nome}`}
                                >
                                  <SelectValue />
                                </SelectTrigger>
                                <SelectContent>
                                  <SelectItem value='predefinito'>
                                    {`Celle vuote: come da opzioni (${svuota ? 'svuotano il campo' : 'lasciano invariato il campo'})`}
                                  </SelectItem>
                                  <SelectItem value='lascia'>
                                    Celle vuote: lasciano invariato il campo
                                  </SelectItem>
                                  <SelectItem
                                    value='svuota'
                                    disabled={
                                      !!targetChiave &&
                                      ts.includes(targetChiave)
                                    }
                                  >
                                    Celle vuote: svuotano il campo (solo record
                                    esistenti)
                                  </SelectItem>
                                </SelectContent>
                              </Select>
                              {sceltaCelleVuote(c.indice, ts) === 'svuota' &&
                                ts.includes('azienda.ragioneSociale') && (
                                  <span className='text-xs text-muted-foreground'>
                                    La ragione sociale è obbligatoria: con una
                                    cella vuota la riga va in errore.
                                  </span>
                                )}
                            </div>
                          )}
                          {ts.length > 0 && (
                            <Select
                              value={sceltaSovrascrittura(c.indice)}
                              onValueChange={(v) =>
                                setSovrascriviValorizzato((current) => ({
                                  ...current,
                                  [c.indice]: v === 'sempre',
                                }))
                              }
                            >
                              <SelectTrigger
                                className='w-72'
                                aria-label={`Sovrascrittura del campo ${c.nome}`}
                              >
                                <SelectValue />
                              </SelectTrigger>
                              <SelectContent>
                                <SelectItem value='sempre'>
                                  Valore presente: sovrascrivi
                                </SelectItem>
                                <SelectItem value='soloVuoto'>
                                  Valore presente: lascia invariato
                                </SelectItem>
                              </SelectContent>
                            </Select>
                          )}
                          {c.soloFormule && !calcolati[c.indice] && (
                            <Button
                              variant='outline'
                              size='sm'
                              className='justify-start'
                              onClick={() => {
                                const next = { ...mapping, [c.indice]: [] }
                                setMapping(next)
                                setTrasf((current) => {
                                  const updated = { ...current }
                                  delete updated[c.indice]
                                  return updated
                                })
                                const bozze = {
                                  ...calcolati,
                                  [c.indice]: bozzaVuota(c.nome, 'Azienda'),
                                }
                                setCalcolati(bozze)
                                ricalcolaDaMapping(next, c.indice, bozze)
                                void traduciFormula(
                                  c.indice,
                                  'Azienda',
                                  next,
                                  bozze
                                )
                              }}
                            >
                              <Sigma className='size-3.5' />
                              Crea campo calcolato dalla formula
                            </Button>
                          )}
                          {calcolati[c.indice] && (
                            <BozzaFormulaCard
                              colonna={{
                                indice: c.indice,
                                nome: c.nome,
                                formula: c.formula ?? null,
                              }}
                              bozza={calcolati[c.indice]!}
                              altre={Object.entries(calcolati)
                                .filter(([i]) => Number(i) !== c.indice)
                                .map(([, b]) => ({
                                  chiave: b.chiave,
                                  etichetta: b.etichetta,
                                }))}
                              onModifica={(patch) => {
                                modificaCalcolato(c.indice, patch)
                                if (
                                  'chiave' in patch &&
                                  patch.chiave !== calcolati[c.indice]!.chiave
                                )
                                  ricalcolaDaMapping(mapping, c.indice, {
                                    ...calcolati,
                                    [c.indice]: {
                                      ...calcolati[c.indice]!,
                                      ...patch,
                                    },
                                  })
                              }}
                              onTraduci={(entita) => {
                                const bozze = {
                                  ...calcolati,
                                  [c.indice]: {
                                    ...calcolati[c.indice]!,
                                    entita,
                                    manuale: false,
                                    espressione: '',
                                    errore: null,
                                  },
                                }
                                setCalcolati(bozze)
                                if (entita !== calcolati[c.indice]!.entita)
                                  ricalcolaDaMapping(mapping, c.indice, bozze)
                                void traduciFormula(
                                  c.indice,
                                  entita,
                                  mapping,
                                  bozze
                                )
                              }}
                              onRimuovi={() => {
                                traduzioneCorrente.current[c.indice] =
                                  (traduzioneCorrente.current[c.indice] ?? 0) +
                                  1
                                setTraduzioniPending((p) => ({
                                  ...p,
                                  [c.indice]: false,
                                }))
                                const bozze = { ...calcolati }
                                delete bozze[c.indice]
                                setCalcolati(bozze)
                                ricalcolaDaMapping(mapping, undefined, bozze)
                              }}
                            />
                          )}
                        </TableCell>
                      </TableRow>
                    )
                  })}
                </TableBody>
              </Table>
            </div>
            {Object.values(calcolati).length > 0 && (
              <Alert>
                <AlertDescription>
                  {Object.values(calcolati).length === 1
                    ? 'Un campo calcolato'
                    : `${Object.values(calcolati).length} campi calcolati`}{' '}
                  verranno creati con l'import:
                  <span className='font-mono'>
                    {' '}
                    {Object.values(calcolati)
                      .map((b) => `custom.${b.chiave}`)
                      .join(', ')}
                  </span>
                  . Sono in sola lettura: il valore si ricalcola dalle formule,
                  non si importa.
                </AlertDescription>
              </Alert>
            )}
            {formuleInCorso && (
              <p role='status' className='text-sm text-muted-foreground'>
                Conversione delle formule in corso…
              </p>
            )}
            {bozzeSenzaEspressione.length > 0 && (
              <Alert variant='destructive'>
                <AlertTriangle />
                <AlertTitle>
                  {bozzeSenzaEspressione.length === 1
                    ? 'Un campo calcolato non ha ancora una formula'
                    : `${bozzeSenzaEspressione.length} campi calcolati non hanno ancora una formula`}
                </AlertTitle>
                <AlertDescription>
                  Completa l'espressione di{' '}
                  <span className='font-medium'>
                    {bozzeSenzaEspressione
                      .map((b) => b.etichetta || 'senza etichetta')
                      .join(', ')}
                  </span>{' '}
                  nella sua colonna, oppure scegli «Non crearlo»: senza formula
                  l'anteprima non può partire.
                </AlertDescription>
              </Alert>
            )}
            <BarraAzioni
              indietro='Indietro'
              etichetta='Continua'
              disabilitato={
                mappingLista.length === 0 ||
                bozzeSenzaEspressione.length > 0 ||
                formuleInCorso
              }
              onIndietro={() => setPasso(0)}
              onAvanti={continuaDalleColonne}
              extra={
                <>
                  {bottoneIgnoraTutte}
                  <Button
                    variant='outline'
                    onClick={() => setSalvaModello(true)}
                    disabled={
                      mappingLista.length === 0 ||
                      bozzeSenzaEspressione.length > 0 ||
                      formuleInCorso
                    }
                  >
                    <Save />
                    Salva come modello
                  </Button>
                </>
              }
            />
          </CardContent>
        </Card>
      )}

      {passo === 2 && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2>Come applicare il file</h2>
            </CardTitle>
            <CardDescription>
              Nulla viene salvato finché non confermi l'anteprima.
            </CardDescription>
          </CardHeader>
          <CardContent className='grid max-w-2xl gap-6'>
            <BarraAzioni
              inAlto
              indietro='Indietro'
              etichetta={
                analizza.isPending
                  ? 'Anteprima in preparazione…'
                  : "Vai all'anteprima"
              }
              titolo='Analizza il file e mostra cosa succederebbe: non salva niente'
              disabilitato={chiaviPossibili.length === 0 || analizza.isPending}
              inCorso={analizza.isPending}
              onIndietro={() => setPasso(1)}
              onAvanti={() => analizza.mutate()}
            />
            {chiaviPossibili.length === 0 ? (
              <Alert variant='destructive'>
                <AlertTriangle />
                <AlertTitle>Manca una chiave</AlertTitle>
                <AlertDescription>
                  Associa almeno una colonna a Partita IVA, Chiave CRM o una
                  chiave esterna.
                </AlertDescription>
              </Alert>
            ) : (
              <fieldset className='grid gap-2'>
                <legend className='mb-1 font-medium'>
                  Chiave di corrispondenza
                </legend>
                <p className='text-sm text-muted-foreground'>
                  Il campo usato per riconoscere un'azienda già presente nel
                  CRM.
                </p>
                <RadioGroup value={chiave} onValueChange={setChiave}>
                  {chiaviPossibili.map((k) => (
                    <label key={k.key} className='flex items-center gap-2'>
                      <RadioGroupItem value={k.key} />
                      {k.label}
                    </label>
                  ))}
                </RadioGroup>
              </fieldset>
            )}
            <fieldset className='grid gap-2'>
              <legend className='mb-1 font-medium'>Modalità</legend>
              <RadioGroup
                value={modalita}
                onValueChange={(v) => setModalita(v as Modalita)}
              >
                {(Object.keys(etichetteModalita) as Modalita[]).map((m) => (
                  <label key={m} className='flex items-start gap-2'>
                    <RadioGroupItem value={m} className='mt-1' />
                    <span>
                      {etichetteModalita[m].titolo}
                      <span className='block text-sm text-muted-foreground'>
                        {etichetteModalita[m].desc}
                      </span>
                    </span>
                  </label>
                ))}
              </RadioGroup>
            </fieldset>
            <fieldset className='grid gap-3'>
              <legend className='mb-1 font-medium'>Altre opzioni</legend>
              <label className='flex items-start gap-2'>
                <Checkbox
                  checked={svuota}
                  onCheckedChange={(c) => setSvuota(c === true)}
                  className='mt-1 rounded-sm'
                />
                <span>
                  Le celle vuote svuotano il valore esistente
                  <span className='block text-sm text-muted-foreground'>
                    Se non spunti, le celle vuote lasciano invariato il dato nel
                    CRM.
                  </span>
                </span>
              </label>
              {me?.isAdmin && (
                <label className='flex items-start gap-2'>
                  <Checkbox
                    checked={creaQualifiche}
                    onCheckedChange={(c) => setCreaQualifiche(c === true)}
                    className='mt-1 rounded-sm'
                  />
                  <span>
                    Crea le qualifiche che non esistono
                    <span className='block text-sm text-muted-foreground'>
                      Altrimenti una qualifica sconosciuta è un errore della
                      riga.
                    </span>
                  </span>
                </label>
              )}
            </fieldset>
            <BarraAzioni
              indietro='Indietro'
              etichetta={
                analizza.isPending
                  ? 'Anteprima in preparazione…'
                  : "Vai all'anteprima"
              }
              titolo='Analizza il file e mostra cosa succederebbe: non salva niente'
              disabilitato={chiaviPossibili.length === 0 || analizza.isPending}
              inCorso={analizza.isPending}
              onIndietro={() => setPasso(1)}
              onAvanti={() => analizza.mutate()}
            />
          </CardContent>
        </Card>
      )}

      {passo === 3 && lotto && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2>Anteprima del risultato</h2>
            </CardTitle>
            <CardDescription>
              Ecco cosa succederebbe. Applica per salvare tutto in un'unica
              operazione, oppure torna indietro.
            </CardDescription>
          </CardHeader>
          <CardContent className='grid gap-4'>
            <LottoDettaglio lotto={lotto} />
            <div className='flex flex-wrap justify-between gap-2'>
              <div className='flex gap-2'>
                <Button variant='ghost' onClick={() => setPasso(2)}>
                  <ArrowLeft />
                  Cambia opzioni
                </Button>
                <Button variant='ghost' onClick={() => annulla.mutate()}>
                  <Undo2 />
                  Annulla import
                </Button>
              </div>
              <Button
                disabled={
                  applica.isPending || lotto.nuovi + lotto.aggiornati === 0
                }
                onClick={() => applica.mutate()}
              >
                {applica.isPending ? (
                  <Loader2 className='animate-spin' />
                ) : (
                  <CheckCircle2 />
                )}
                Applica {formatNumero(lotto.nuovi + lotto.aggiornati)} modifiche
              </Button>
            </div>
          </CardContent>
        </Card>
      )}

      {passo === 4 && lotto && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2>Import completato</h2>
            </CardTitle>
            <CardDescription>
              {formatNumero(lotto.nuovi)} aziende nuove,{' '}
              {formatNumero(lotto.aggiornati)} aggiornate. Le modifiche sono
              nello storico con il riferimento al lotto #{lotto.id}.
            </CardDescription>
          </CardHeader>
          <CardContent className='grid gap-4'>
            <VerificheDopoImport lottoId={lotto.id} />
            <div className='flex flex-wrap gap-2'>
              <Button asChild>
                <Link to='/companies'>Vai alle aziende</Link>
              </Button>
              <Button variant='outline' asChild>
                <Link to='/setup/import/$id' params={{ id: String(lotto.id) }}>
                  Dettaglio del lotto
                </Link>
              </Button>
              <Button variant='ghost' onClick={ricomincia}>
                <FileUp />
                Nuovo import
              </Button>
            </div>
          </CardContent>
        </Card>
      )}

      {trasfAperta !== null && anteprima && (
        <EditorTrasformazione
          colonna={anteprima.colonne[trasfAperta]!.nome}
          esempi={anteprima.colonne[trasfAperta]!.esempi}
          iniziale={trasf[trasfAperta]}
          onClose={() => setTrasfAperta(null)}
          onSave={(t) => {
            setTrasf((p) => {
              const n = { ...p }
              if (t) n[trasfAperta] = { ...t, colonna: trasfAperta }
              else delete n[trasfAperta]
              return n
            })
            setTrasfAperta(null)
          }}
        />
      )}

      <SalvaModello
        open={salvaModello}
        onOpenChange={setSalvaModello}
        definizione={() => ({
          mapping: mappingLista.map((m) => ({
            nome: anteprima!.colonne[m.colonna]!.nome,
            target: m.target,
          })),
          trasformazioni: Object.values(trasf).map((t) => ({
            ...t,
            nome: anteprima!.colonne[t.colonna]!.nome,
          })),
          celleVuote: Object.entries(celleVuoteMappate()).map(
            ([i, svuota]) => ({
              nome: anteprima!.colonne[Number(i)]!.nome,
              svuota,
            })
          ),
          sovrascrittura: Object.entries(sovrascritturaMappata()).map(
            ([i, sovrascrivi]) => ({
              nome: anteprima!.colonne[Number(i)]!.nome,
              sovrascrivi,
            })
          ),
          chiave,
          modalita,
        })}
      />
    </div>
  )
}

/** Verifiche e arricchimenti da lanciare subito sui record importati ("controlli dopo l'import"). */
function VerificheDopoImport({ lottoId }: { lottoId: number }) {
  const { data } = useQuery({
    queryKey: ['import', 'record', lottoId],
    queryFn: async () =>
      (
        await api.get<{ aziende: number[]; contatti: number[] }>(
          `/import/${lottoId}/record`
        )
      ).data,
  })
  if (!data || (data.aziende.length === 0 && data.contatti.length === 0))
    return null
  return (
    <div className='grid gap-2 rounded-md border p-3'>
      <p className='text-sm font-medium'>
        Vuoi verificare subito i record importati?
      </p>
      <div className='flex flex-wrap items-center gap-3 text-sm'>
        {data.contatti.length > 0 && (
          <span className='flex items-center gap-2'>
            {formatNumero(data.contatti.length)} contatti
            <AzioniArricchimento
              entita='Contatto'
              selezione={{ ids: data.contatti }}
              n={data.contatti.length}
            />
          </span>
        )}
        {data.aziende.length > 0 && (
          <span className='flex items-center gap-2'>
            {formatNumero(data.aziende.length)} aziende
            <AzioniArricchimento
              entita='Azienda'
              selezione={{ ids: data.aziende }}
              n={data.aziende.length}
            />
          </span>
        )}
      </div>
    </div>
  )
}

function EditorTrasformazione({
  colonna,
  esempi,
  iniziale,
  onSave,
  onClose,
}: {
  colonna: string
  esempi: string[]
  iniziale?: Trasformazione
  onSave: (t: Trasformazione | null) => void
  onClose: () => void
}) {
  const [righe, setRighe] = useState<{ da: string; a: string }[]>(
    iniziale
      ? Object.entries(iniziale.mappa).map(([da, a]) => ({ da, a: a ?? '' }))
      : esempi.slice(0, 5).map((e) => ({ da: e, a: '' }))
  )
  const [altriVuoti, setAltriVuoti] = useState(iniziale?.altriVuoti ?? false)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className='sm:max-w-lg'>
        <DialogHeader>
          <DialogTitle>Sostituisci valori: {colonna}</DialogTitle>
          <DialogDescription>
            Esempio: "NO" → "Non contattabile". Il confronto ignora maiuscole e
            spazi.
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-2'>
          {righe.map((r, i) => (
            <div
              key={i}
              className='grid grid-cols-[1fr_auto_1fr] items-center gap-2'
            >
              <Input
                aria-label={`Valore nel file ${i + 1}`}
                value={r.da}
                onChange={(e) =>
                  setRighe(
                    righe.map((x, j) =>
                      j === i ? { ...x, da: e.target.value } : x
                    )
                  )
                }
              />
              <ArrowRight className='size-4' aria-hidden />
              <Input
                aria-label={`Nuovo valore ${i + 1}`}
                placeholder='(vuoto)'
                value={r.a}
                onChange={(e) =>
                  setRighe(
                    righe.map((x, j) =>
                      j === i ? { ...x, a: e.target.value } : x
                    )
                  )
                }
              />
            </div>
          ))}
          <Button
            variant='outline'
            size='sm'
            className='justify-self-start'
            onClick={() => setRighe([...righe, { da: '', a: '' }])}
          >
            Aggiungi riga
          </Button>
          <label className='flex items-center gap-2 text-sm'>
            <Checkbox
              checked={altriVuoti}
              onCheckedChange={(c) => setAltriVuoti(c === true)}
            />
            Gli altri valori diventano vuoti
          </label>
        </div>
        <DialogFooter>
          {iniziale && (
            <Button
              variant='ghost'
              className='me-auto'
              onClick={() => onSave(null)}
            >
              Rimuovi sostituzioni
            </Button>
          )}
          <Button variant='ghost' onClick={onClose}>
            Annulla
          </Button>
          <Button
            onClick={() => {
              const mappa = Object.fromEntries(
                righe
                  .filter((r) => r.da.trim() !== '')
                  .map((r) => [
                    r.da.trim(),
                    r.a.trim() === '' ? null : r.a.trim(),
                  ])
              )
              onSave(
                Object.keys(mappa).length
                  ? { colonna: 0, mappa, altriVuoti }
                  : null
              )
            }}
          >
            Salva
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function SalvaModello({
  open,
  onOpenChange,
  definizione,
}: {
  open: boolean
  onOpenChange: (o: boolean) => void
  definizione: () => unknown
}) {
  const qc = useQueryClient()
  const [nome, setNome] = useState('')
  const m = useMutation({
    mutationFn: async () =>
      api.post('/import/modelli', { nome, definizione: definizione() }),
    onSuccess: () => {
      toast.success('Modello salvato')
      qc.invalidateQueries({ queryKey: ['import', 'modelli'] })
      onOpenChange(false)
    },
  })
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className='sm:max-w-md'>
        <form
          className='grid gap-4'
          onSubmit={(e) => {
            e.preventDefault()
            if (nome.trim()) m.mutate()
          }}
        >
          <DialogHeader>
            <DialogTitle>Salva modello di mapping</DialogTitle>
            <DialogDescription>
              Per riusare queste associazioni con file dello stesso formato. Con
              lo stesso nome si sovrascrive.
            </DialogDescription>
          </DialogHeader>
          <div className='grid gap-1.5'>
            <Label htmlFor='modello-nome'>Nome</Label>
            <Input
              id='modello-nome'
              value={nome}
              onChange={(e) => setNome(e.target.value)}
              required
              autoFocus
            />
          </div>
          <DialogFooter>
            <Button
              type='button'
              variant='ghost'
              onClick={() => onOpenChange(false)}
            >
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

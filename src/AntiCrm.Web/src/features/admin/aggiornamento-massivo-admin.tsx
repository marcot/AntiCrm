import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, Trash2 } from 'lucide-react'
import {
  api,
  errorMessage,
  type Colonna,
  type EntityQuery,
  type Filtro,
} from '@/lib/api'
import { formatNumero } from '@/lib/format'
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
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { AggiornamentoMassivoDialog } from '@/features/entita/aggiornamento-massivo'
import { operatoreLabel } from '@/features/entita/query-state'
import { useOggetti } from '@/features/oggetti/api'

type RigaFiltro = { campo: string; op: string; valore: string }

const senzaValore = ['isEmpty', 'isNotEmpty']
const numerici = ['Numero', 'Valuta', 'Percentuale']

/** Bersaglio scelto nel menu: entità core, lead, opportunità, oppure «oggetto:<id>». */
const BERSAGLI_CORE = [
  { value: 'azienda', label: 'Aziende', api: 'azienda' },
  { value: 'contatto', label: 'Contatti', api: 'contatto' },
  { value: 'lead', label: 'Lead', api: 'lead' },
  { value: 'opportunita', label: 'Opportunità', api: 'opportunita' },
]

/** Valore del filtro nel formato atteso dal server: numero per i campi numerici, lista per in/notIn. */
function valoreFiltro(riga: RigaFiltro, colonna: Colonna | undefined): unknown {
  if (senzaValore.includes(riga.op)) return undefined
  if (riga.op === 'in' || riga.op === 'notIn')
    return riga.valore
      .split(',')
      .map((v) => v.trim())
      .filter(Boolean)
  if (colonna && numerici.includes(colonna.tipo)) return Number(riga.valore)
  return riga.valore
}

/**
 * Aggiornamento massivo dall'amministrazione: si sceglie un bersaglio (aziende, contatti, lead,
 * opportunità o un oggetto custom), un filtro, si vede quanti record seleziona e poi si apre
 * anteprima e conferma, lo stesso dialogo delle liste.
 */
export function AggiornamentoMassivoAdminPage() {
  const { data: oggetti = [] } = useOggetti()
  const [bersaglio, setBersaglio] = useState<string | undefined>()
  const [righe, setRighe] = useState<RigaFiltro[]>([
    { campo: '', op: '', valore: '' },
  ])
  const [query, setQuery] = useState<EntityQuery | null>(null)
  const [dialogoAperto, setDialogoAperto] = useState(false)

  const oggettoId = bersaglio?.startsWith('oggetto:')
    ? Number(bersaglio.slice(8))
    : undefined
  const fonte =
    bersaglio === 'lead' || bersaglio === 'opportunita' ? bersaglio : undefined
  const entitaCore =
    bersaglio === 'azienda'
      ? 'Azienda'
      : bersaglio === 'contatto'
        ? 'Contatto'
        : undefined
  const apiEntita =
    oggettoId !== undefined
      ? 'oggetto'
      : (BERSAGLI_CORE.find((b) => b.value === bersaglio)?.api ?? '')
  const scelto = bersaglio !== undefined

  const { data: catalogo = [] } = useQuery({
    queryKey: ['massivo-filtri', apiEntita, oggettoId],
    queryFn: async () =>
      (
        await api.get<Colonna[]>(`/aggiornamenti-massivi/filtri/${apiEntita}`, {
          params: { oggettoId },
        })
      ).data,
    enabled: scelto,
  })
  const conteggio = useQuery({
    queryKey: ['massivo-conteggio', apiEntita, oggettoId, query],
    queryFn: async () =>
      (
        await api.post<{ total: number }>('/aggiornamenti-massivi/conteggio', {
          entita: apiEntita,
          oggettoCustomId: oggettoId,
          query,
        })
      ).data.total,
    enabled: query !== null && scelto,
  })

  const colonnaDi = (key: string) => catalogo.find((c) => c.key === key)
  const aggiorna = (i: number, parte: Partial<RigaFiltro>) =>
    setRighe((prev) => prev.map((r, k) => (k === i ? { ...r, ...parte } : r)))
  const completo = righe.every(
    (r) =>
      r.campo !== '' &&
      r.op !== '' &&
      (senzaValore.includes(r.op) || r.valore.trim() !== '')
  )

  const calcola = () => {
    if (!scelto) return
    const filters: Filtro[] = righe.map((r) => {
      const valore = valoreFiltro(r, colonnaDi(r.campo))
      return valore === undefined
        ? { field: r.campo, op: r.op }
        : { field: r.campo, op: r.op, value: valore }
    })
    setDialogoAperto(false)
    setQuery({ filters, sort: [], columns: [], page: 1, pageSize: 50 })
  }

  const cambiaBersaglio = (valore: string) => {
    setBersaglio(valore)
    setRighe([{ campo: '', op: '', valore: '' }])
    setQuery(null)
  }

  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle
          title='Aggiornamento massivo'
          desc='Scegli cosa aggiornare e un filtro: vedrai quanti record seleziona, poi anteprima e conferma prima di cambiare qualsiasi dato.'
        />

        <div className='grid gap-2 sm:max-w-md'>
          <Label>Cosa aggiornare</Label>
          <Select value={bersaglio} onValueChange={cambiaBersaglio}>
            <SelectTrigger aria-label='Cosa aggiornare'>
              <SelectValue placeholder='Scegli un’entità o un oggetto custom' />
            </SelectTrigger>
            <SelectContent>
              {BERSAGLI_CORE.map((b) => (
                <SelectItem key={b.value} value={b.value}>
                  {b.label}
                </SelectItem>
              ))}
              {oggetti.map((o) => (
                <SelectItem key={o.id} value={`oggetto:${o.id}`}>
                  {o.plurale || o.nome}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>

        {scelto && (
          <section className='grid gap-3'>
            <h2 className='text-sm font-medium'>Filtro</h2>
            {righe.map((r, i) => {
              const colonna = colonnaDi(r.campo)
              return (
                <div
                  key={i}
                  className='grid gap-2 sm:grid-cols-[1.2fr_1fr_1.2fr_auto] sm:items-end'
                >
                  <Select
                    value={r.campo || undefined}
                    onValueChange={(v) =>
                      aggiorna(i, {
                        campo: v,
                        op: colonnaDi(v)?.operatori[0] ?? '',
                        valore: '',
                      })
                    }
                  >
                    <SelectTrigger aria-label='Campo del filtro'>
                      <SelectValue placeholder='Campo' />
                    </SelectTrigger>
                    <SelectContent>
                      {catalogo.map((c) => (
                        <SelectItem key={c.key} value={c.key}>
                          {c.label}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  <Select
                    value={r.op || undefined}
                    onValueChange={(v) => aggiorna(i, { op: v })}
                    disabled={!colonna}
                  >
                    <SelectTrigger aria-label='Condizione'>
                      <SelectValue placeholder='Condizione' />
                    </SelectTrigger>
                    <SelectContent>
                      {(colonna?.operatori ?? []).map((op) => (
                        <SelectItem key={op} value={op}>
                          {operatoreLabel[op] ?? op}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  {senzaValore.includes(r.op) ? (
                    <span className='text-sm text-muted-foreground'>
                      Nessun valore
                    </span>
                  ) : (
                    <Input
                      aria-label='Valore del filtro'
                      value={r.valore}
                      onChange={(e) => aggiorna(i, { valore: e.target.value })}
                    />
                  )}
                  <Button
                    variant='ghost'
                    size='icon'
                    aria-label='Rimuovi condizione'
                    disabled={righe.length === 1}
                    onClick={() =>
                      setRighe((prev) => prev.filter((_, k) => k !== i))
                    }
                  >
                    <Trash2 />
                  </Button>
                </div>
              )
            })}
            <div className='flex flex-wrap gap-2'>
              <Button
                variant='outline'
                size='sm'
                onClick={() =>
                  setRighe((prev) => [
                    ...prev,
                    { campo: '', op: '', valore: '' },
                  ])
                }
              >
                <Plus />
                Aggiungi condizione
              </Button>
              <Button size='sm' onClick={calcola} disabled={!completo}>
                Calcola i record selezionati
              </Button>
            </div>
          </section>
        )}

        {query && scelto && (
          <section className='flex flex-wrap items-center gap-3 rounded-md border p-4'>
            <span className='text-sm'>
              {conteggio.isLoading
                ? 'Calcolo in corso…'
                : conteggio.error
                  ? errorMessage(conteggio.error)
                  : `Il filtro seleziona ${formatNumero(conteggio.data ?? 0)} record.`}
            </span>
            {conteggio.data !== undefined && conteggio.data > 0 && (
              <>
                <Button size='sm' onClick={() => setDialogoAperto(true)}>
                  Imposta valori e anteprima
                </Button>
                <AggiornamentoMassivoDialog
                  entita={entitaCore as 'Azienda' | 'Contatto' | undefined}
                  fonte={fonte}
                  oggettoId={oggettoId}
                  selezione={{ ids: [], query }}
                  n={conteggio.data}
                  senzaTrigger
                  aperto={dialogoAperto}
                  onAperturaChange={setDialogoAperto}
                />
              </>
            )}
            {conteggio.data === 0 && (
              <span className='text-sm text-muted-foreground'>
                Nessun record da aggiornare.
              </span>
            )}
          </section>
        )}
      </Main>
    </>
  )
}

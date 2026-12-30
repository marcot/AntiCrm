import { useDeferredValue, useState } from 'react'
import { Plus, Trash2, X } from 'lucide-react'
import type { Colonna, Filtro } from '@/lib/api'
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
import { useCatalogo } from '@/features/entita/catalogo'
import { FiltriBar, FiltriBarTrigger } from '@/features/entita/filtri'
import { useOggetti } from '@/features/oggetti/api'
import {
  MAX_DIMENSIONI,
  MAX_MISURE,
  componenteVuoto,
  entitaKey,
  funzioni,
  indiceOrdinamento,
  vizLabel,
  type Componente,
  type Direzione,
  type Funzione,
  type Misura,
  type Viz,
  useCatalogoOggetto,
} from './api'
import { ComponenteCardLive } from './grafico'

const NESSUNA = '__nessuna__'
const MISURA = '__misura__'
const DATA_AGGIORNAMENTO = 'updatedAt'
const dataSpecifica = (value: unknown) =>
  typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : ''

/** L'intervallo del componente usa il filtro data già supportato dal motore query. */
function intervalloAggiornamento(filters: Filtro[]) {
  const range = filters.find(
    (f) =>
      f.field === DATA_AGGIORNAMENTO &&
      f.op === 'between' &&
      Array.isArray(f.value)
  )
  if (range && Array.isArray(range.value))
    return {
      da: dataSpecifica(range.value[0]),
      a: dataSpecifica(range.value[1]),
    }
  return {
    da: dataSpecifica(
      filters.find((f) => f.field === DATA_AGGIORNAMENTO && f.op === 'gte')
        ?.value
    ),
    a: dataSpecifica(
      filters.find((f) => f.field === DATA_AGGIORNAMENTO && f.op === 'lte')
        ?.value
    ),
  }
}

function conIntervalloAggiornamento(
  filters: Filtro[],
  da: string,
  a: string
): Filtro[] {
  const altri = filters.filter(
    (f) =>
      f.field !== DATA_AGGIORNAMENTO ||
      !['between', 'gte', 'lte'].includes(f.op)
  )
  if (da && a)
    return [
      ...altri,
      { field: DATA_AGGIORNAMENTO, op: 'between', value: [da, a] },
    ]
  if (da) return [...altri, { field: DATA_AGGIORNAMENTO, op: 'gte', value: da }]
  if (a) return [...altri, { field: DATA_AGGIORNAMENTO, op: 'lte', value: a }]
  return altri
}

type Props = {
  aperto: boolean
  /** null = nuovo componente. */
  iniziale: Componente | null
  onChiudi: () => void
  onSalva: (c: Componente) => void
}

/** Il contenuto del dialog si monta solo quando è aperto: ogni apertura riparte dallo stato iniziale, senza effect. */
export function EditorComponente({
  aperto,
  iniziale,
  onChiudi,
  onSalva,
}: Props) {
  return (
    <Dialog open={aperto} onOpenChange={(o) => !o && onChiudi()}>
      <DialogContent className='max-h-[92vh] overflow-y-auto sm:max-w-4xl'>
        <CorpoEditor
          iniziale={iniziale}
          onChiudi={onChiudi}
          onSalva={onSalva}
        />
      </DialogContent>
    </Dialog>
  )
}

function CorpoEditor({ iniziale, onChiudi, onSalva }: Omit<Props, 'aperto'>) {
  const [bozza, setBozza] = useState<Componente>(() =>
    iniziale ? structuredClone(iniziale) : componenteVuoto()
  )

  const { data: oggetti = [] } = useOggetti()
  const { data: catBase = [] } = useCatalogo(
    bozza.entita === 'Contatto' ? 'Contatto' : 'Azienda'
  )
  const { data: catOggetto = [] } = useCatalogoOggetto(
    bozza.entita === 'Oggetto' ? bozza.oggettoId : null
  )
  const colonne: Colonna[] = bozza.entita === 'Oggetto' ? catOggetto : catBase

  const dimensioni = colonne.filter(
    (c) => c.tipo !== 'TestoLungo' && c.tipo !== 'Url'
  )
  const numeriche = colonne.filter((c) => c.tipo === 'Numero')
  const intervallo = intervalloAggiornamento(bozza.filtro.filters)
  const imposta = (patch: Partial<Componente>) =>
    setBozza((b) => ({ ...b, ...patch }))
  const impostaIntervallo = (da: string, a: string) =>
    setBozza((b) => ({
      ...b,
      filtro: { filters: conIntervalloAggiornamento(b.filtro.filters, da, a) },
    }))

  // L'ordinamento segue il suo campo: se lo si sostituisce passa al nuovo, se lo si rimuove si torna alla prima misura.
  const impostaDimensione = (i: number, key: string) =>
    imposta({
      dimensioni: bozza.dimensioni.map((d, j) => (j === i ? key : d)),
      ...(bozza.ordinamento?.campo === bozza.dimensioni[i]
        ? { ordinamento: { ...bozza.ordinamento, campo: key } }
        : {}),
    })
  const rimuoviDimensione = (i: number) => {
    const dimensioni = bozza.dimensioni.filter((_, j) => j !== i)
    imposta({
      dimensioni,
      ...(bozza.ordinamento?.campo === bozza.dimensioni[i]
        ? { ordinamento: null }
        : {}),
      ...(dimensioni.length === 0 ||
      (bozza.viz === 'barre-stacked' && dimensioni.length !== 2)
        ? { viz: 'griglia' as Viz }
        : {}),
    })
  }
  const aggiungiDimensione = () => {
    const libera = dimensioni.find((c) => !bozza.dimensioni.includes(c.key))
    if (libera) imposta({ dimensioni: [...bozza.dimensioni, libera.key] })
  }

  const cambiaEntita = (key: string) => {
    // Cambiare entità azzera filtri, dimensione e misure: i campi non sono più gli stessi.
    const base = {
      filtro: { filters: [] },
      dimensioni: [],
      misure: [{ funzione: 'count' as Funzione }],
      ordinamento: null,
      viz: 'griglia' as Viz,
    }
    if (key.startsWith('oggetto:'))
      imposta({ ...base, entita: 'Oggetto', oggettoId: Number(key.slice(8)) })
    else
      imposta({
        ...base,
        entita: key as 'Azienda' | 'Contatto',
        oggettoId: null,
      })
  }

  const impostaMisura = (i: number, patch: Partial<Misura>) => {
    const misure = bozza.misure.map((m, j) => {
      if (j !== i) return m
      const nuova = { ...m, ...patch }
      // SUM/AVG/MIN/MAX richiedono una colonna numerica: una scelta precedente non valida si azzera.
      if (
        nuova.funzione !== 'count' &&
        !numeriche.some((c) => c.key === nuova.colonna)
      )
        nuova.colonna = null
      return nuova
    })
    imposta({
      misure,
      ...(bozza.viz === 'barre-stacked' &&
      misure.some((m) => m.funzione !== 'count' && m.funzione !== 'sum')
        ? { viz: 'griglia' as Viz }
        : {}),
    })
  }

  const misureOk =
    bozza.misure.length > 0 &&
    bozza.misure.every((m) => m.funzione === 'count' || !!m.colonna)
  const misureStackabili =
    bozza.misure.length > 0 &&
    bozza.misure.every((m) => m.funzione === 'count' || m.funzione === 'sum')
  const maxDimensioni = bozza.viz === 'barre-stacked' ? 2 : MAX_DIMENSIONI
  const prima = bozza.misure[0]?.funzione
  const vizOk =
    bozza.viz === 'griglia' ||
    (bozza.dimensioni.length > 0 &&
      (bozza.viz !== 'torta' || prima === 'count' || prima === 'sum') &&
      (bozza.viz !== 'barre-stacked' ||
        (bozza.dimensioni.length === 2 && misureStackabili)))
  const entitaOk = bozza.entita !== 'Oggetto' || !!bozza.oggettoId
  const ordinamento =
    indiceOrdinamento(bozza) === null ? null : bozza.ordinamento!
  const etichettaColonna = (key: string) => {
    const c = colonne.find((x) => x.key === key)
    if (!c) return key
    return c.gruppo !== 'Azienda' && c.gruppo !== 'Contatto'
      ? `${c.gruppo} · ${c.label}`
      : c.label
  }
  const valido = misureOk && vizOk && entitaOk

  // L'anteprima aspetta che si smetta di digitare/scegliere.
  const anteprima = useDeferredValue(bozza)

  return (
    <>
      <DialogHeader>
        <DialogTitle>
          {iniziale ? 'Modifica componente' : 'Nuovo componente'}
        </DialogTitle>
        <DialogDescription>
          Scegli cosa aggregare, un filtro e, se vuoi, un raggruppamento.
          L'anteprima si aggiorna da sola.
        </DialogDescription>
      </DialogHeader>

      <div className='grid gap-4'>
        <div className='grid gap-4 sm:grid-cols-2'>
          <div className='grid gap-1.5'>
            <Label htmlFor='comp-titolo'>Titolo</Label>
            <Input
              id='comp-titolo'
              value={bozza.titolo ?? ''}
              onChange={(e) => imposta({ titolo: e.target.value })}
              placeholder='Es. Aziende per qualifica'
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='comp-entita'>Dati da aggregare</Label>
            <Select value={entitaKey(bozza)} onValueChange={cambiaEntita}>
              <SelectTrigger id='comp-entita' className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='Azienda'>Aziende</SelectItem>
                <SelectItem value='Contatto'>Contatti</SelectItem>
                {oggetti
                  .filter((o) => o.attivo)
                  .map((o) => (
                    <SelectItem key={o.id} value={`oggetto:${o.id}`}>
                      {o.plurale}
                    </SelectItem>
                  ))}
              </SelectContent>
            </Select>
          </div>
        </div>

        <div className='grid gap-1.5'>
          <Label>Filtro</Label>
          <div className='flex flex-wrap items-center gap-2'>
            <FiltriBarTrigger
              colonne={colonne}
              filters={bozza.filtro.filters}
              onChange={(filters) => imposta({ filtro: { filters } })}
            />
            <FiltriBar
              colonne={colonne}
              filters={bozza.filtro.filters}
              mostraLogica
              onChange={(filters) => imposta({ filtro: { filters } })}
            />
          </div>
        </div>

        {colonne.some((c) => c.key === DATA_AGGIORNAMENTO) && (
          <div className='grid gap-2 sm:grid-cols-2'>
            <div className='grid gap-1.5'>
              <Label htmlFor='comp-aggiornato-da'>
                Ultimo aggiornamento da
              </Label>
              <Input
                id='comp-aggiornato-da'
                type='date'
                value={intervallo.da}
                onChange={(e) =>
                  impostaIntervallo(
                    e.target.value,
                    intervallo.a && e.target.value > intervallo.a
                      ? ''
                      : intervallo.a
                  )
                }
              />
            </div>
            <div className='grid gap-1.5'>
              <Label htmlFor='comp-aggiornato-a'>Ultimo aggiornamento a</Label>
              <Input
                id='comp-aggiornato-a'
                type='date'
                value={intervallo.a}
                onChange={(e) =>
                  impostaIntervallo(
                    intervallo.da &&
                      e.target.value &&
                      e.target.value < intervallo.da
                      ? ''
                      : intervallo.da,
                    e.target.value
                  )
                }
              />
            </div>
          </div>
        )}

        <fieldset className='grid gap-2'>
          <legend className='mb-1 text-sm font-medium'>
            Raggruppa per (fino a {MAX_DIMENSIONI} campi)
          </legend>
          {bozza.dimensioni.map((d, i) => (
            <div key={i} className='flex items-center gap-2 sm:max-w-sm'>
              <Select value={d} onValueChange={(v) => impostaDimensione(i, v)}>
                <SelectTrigger
                  aria-label={`Raggruppamento ${i + 1}`}
                  className='w-full'
                >
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {dimensioni
                    .filter(
                      (c) => c.key === d || !bozza.dimensioni.includes(c.key)
                    )
                    .map((c) => (
                      <SelectItem key={c.key} value={c.key}>
                        {c.gruppo !== 'Azienda' && c.gruppo !== 'Contatto'
                          ? `${c.gruppo} · ${c.label}`
                          : c.label}
                      </SelectItem>
                    ))}
                </SelectContent>
              </Select>
              <Button
                type='button'
                variant='ghost'
                size='icon'
                aria-label={`Rimuovi raggruppamento ${i + 1}`}
                onClick={() => rimuoviDimensione(i)}
              >
                <X />
              </Button>
            </div>
          ))}
          {bozza.dimensioni.length === 0 && (
            <p className='text-sm text-muted-foreground'>
              Nessun raggruppamento: valori complessivi.
            </p>
          )}
          {bozza.dimensioni.length < maxDimensioni && (
            <Button
              type='button'
              variant='outline'
              size='sm'
              className='w-fit'
              onClick={() => aggiungiDimensione()}
            >
              <Plus /> Aggiungi raggruppamento
            </Button>
          )}
          {bozza.dimensioni.length > 0 && (
            <div className='mt-1 grid gap-2 sm:grid-cols-[minmax(0,24rem)_10rem]'>
              <div className='grid gap-1.5'>
                <Label
                  htmlFor='comp-ordina'
                  className='text-xs text-muted-foreground'
                >
                  Ordina per
                </Label>
                <Select
                  value={ordinamento?.campo ?? MISURA}
                  onValueChange={(v) =>
                    imposta({
                      ordinamento:
                        v === MISURA
                          ? null
                          : {
                              campo: v,
                              direzione: ordinamento?.direzione ?? 'asc',
                            },
                    })
                  }
                >
                  <SelectTrigger id='comp-ordina' className='w-full'>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value={MISURA}>
                      Prima misura (dal valore più alto)
                    </SelectItem>
                    {bozza.dimensioni.map((d) => (
                      <SelectItem key={d} value={d}>
                        {etichettaColonna(d)}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
              {ordinamento && (
                <div className='grid gap-1.5'>
                  <Label
                    htmlFor='comp-ordina-direzione'
                    className='text-xs text-muted-foreground'
                  >
                    Direzione
                  </Label>
                  <Select
                    value={ordinamento.direzione}
                    onValueChange={(v) =>
                      imposta({
                        ordinamento: {
                          ...ordinamento,
                          direzione: v as Direzione,
                        },
                      })
                    }
                  >
                    <SelectTrigger
                      id='comp-ordina-direzione'
                      className='w-full'
                    >
                      <SelectValue />
                    </SelectTrigger>
                    <SelectContent>
                      <SelectItem value='asc'>Crescente (A→Z)</SelectItem>
                      <SelectItem value='desc'>Decrescente (Z→A)</SelectItem>
                    </SelectContent>
                  </Select>
                </div>
              )}
              {ordinamento && bozza.viz === 'torta' && (
                <p className='text-xs text-muted-foreground sm:col-span-2'>
                  La torta mostra sempre le fette dalla più grande; l'ordine
                  vale per la tabella.
                </p>
              )}
            </div>
          )}
        </fieldset>

        <fieldset className='grid gap-2'>
          <legend className='mb-1 text-sm font-medium'>
            Misure (da 1 a {MAX_MISURE})
          </legend>
          {bozza.misure.map((m, i) => (
            <div
              key={i}
              className='grid grid-cols-[9rem_1fr_auto] items-end gap-2'
            >
              <div className='grid gap-1.5'>
                <Label
                  htmlFor={`misura-f-${i}`}
                  className='text-xs text-muted-foreground'
                >
                  Funzione
                </Label>
                <Select
                  value={m.funzione}
                  onValueChange={(v) =>
                    impostaMisura(i, { funzione: v as Funzione })
                  }
                >
                  <SelectTrigger id={`misura-f-${i}`} className='w-full'>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    {funzioni.map((f) => (
                      <SelectItem key={f.value} value={f.value}>
                        {f.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
              <div className='grid gap-1.5'>
                <Label
                  htmlFor={`misura-c-${i}`}
                  className='text-xs text-muted-foreground'
                >
                  {m.funzione === 'count'
                    ? 'Campo (facoltativo)'
                    : 'Campo numerico'}
                </Label>
                <Select
                  value={m.colonna ?? NESSUNA}
                  onValueChange={(v) =>
                    impostaMisura(i, { colonna: v === NESSUNA ? null : v })
                  }
                >
                  <SelectTrigger id={`misura-c-${i}`} className='w-full'>
                    <SelectValue placeholder='Scegli un campo…' />
                  </SelectTrigger>
                  <SelectContent>
                    {m.funzione === 'count' && (
                      <SelectItem value={NESSUNA}>Tutte le righe</SelectItem>
                    )}
                    {(m.funzione === 'count' ? colonne : numeriche).map((c) => (
                      <SelectItem key={c.key} value={c.key}>
                        {c.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
              <Button
                variant='ghost'
                size='icon'
                aria-label={`Rimuovi misura ${i + 1}`}
                disabled={bozza.misure.length === 1}
                onClick={() =>
                  imposta({ misure: bozza.misure.filter((_, j) => j !== i) })
                }
              >
                <Trash2 />
              </Button>
            </div>
          ))}
          {numeriche.length === 0 &&
            bozza.misure.some((m) => m.funzione !== 'count') && (
              <p className='text-xs text-muted-foreground'>
                Questi dati non hanno campi numerici: usa il conteggio.
              </p>
            )}
          <div>
            <Button
              variant='outline'
              size='sm'
              disabled={bozza.misure.length >= MAX_MISURE}
              onClick={() =>
                imposta({ misure: [...bozza.misure, { funzione: 'count' }] })
              }
            >
              <Plus />
              Aggiungi misura
            </Button>
          </div>
        </fieldset>

        <div className='grid gap-1.5 sm:max-w-sm'>
          <Label htmlFor='comp-viz'>Visualizzazione</Label>
          <Select
            value={bozza.viz}
            onValueChange={(v) => imposta({ viz: v as Viz })}
          >
            <SelectTrigger id='comp-viz' className='w-full'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {(Object.keys(vizLabel) as Viz[]).map((v) => (
                <SelectItem
                  key={v}
                  value={v}
                  disabled={
                    v !== 'griglia' &&
                    (bozza.dimensioni.length === 0 ||
                      (v === 'torta' && prima !== 'count' && prima !== 'sum') ||
                      (v === 'barre-stacked' &&
                        (bozza.dimensioni.length !== 2 || !misureStackabili)))
                  }
                >
                  {vizLabel[v]}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
          <p className='text-xs text-muted-foreground'>
            {bozza.viz === 'barre-stacked'
              ? 'Il primo raggruppamento definisce le colonne, il secondo le serie impilate. Sono supportati Conteggio e Somma.'
              : 'I grafici richiedono un raggruppamento; la torta usa la prima misura (conteggio o somma). Le barre stacked richiedono due raggruppamenti e misure di conteggio o somma.'}
          </p>
        </div>

        <section aria-label='Anteprima' className='grid gap-2'>
          <h3 className='text-sm font-medium'>Anteprima</h3>
          {valido ? (
            <ComponenteCardLive componente={anteprima} />
          ) : (
            <p className='text-sm text-muted-foreground'>
              Completa la configurazione per vedere l'anteprima.
            </p>
          )}
        </section>
      </div>

      <DialogFooter>
        <Button variant='ghost' onClick={onChiudi}>
          Annulla
        </Button>
        <Button
          disabled={!valido}
          onClick={() =>
            onSalva({ ...bozza, titolo: bozza.titolo?.trim() || null })
          }
        >
          {iniziale ? 'Applica' : 'Aggiungi'}
        </Button>
      </DialogFooter>
    </>
  )
}

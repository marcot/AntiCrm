import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api, type Colonna, type Entita } from '@/lib/api'
import { Input } from '@/components/ui/input'

/** L'ambito di una formula: un'entità (Azienda/Contatto) o un oggetto custom per id. */
export type ScopeFormula = Entita | { oggetto: number }

/**
 * Le colonne che una formula può leggere: il catalogo dell'entità o dell'oggetto custom.
 * Stessa cache delle liste (['catalogo', …], ['oggetto-cat', …]), quindi resta aggiornata
 * quando l'Admin salva campi o campi calcolati.
 */
// eslint-disable-next-line react-refresh/only-export-components
export function useRiferimentiFormula(scope: ScopeFormula) {
  const oggetto = typeof scope === 'object' ? scope.oggetto : null
  return useQuery({
    queryKey: oggetto === null ? ['catalogo', scope] : ['oggetto-cat', oggetto],
    queryFn: async () =>
      oggetto === null
        ? (await api.get<Colonna[]>(`/catalogo/${scope}`)).data
        : (await api.get<Colonna[]>(`/oggetti/${oggetto}/catalogo`)).data,
    staleTime: 60_000,
  })
}

/**
 * L'aiuto «quali colonne si usano nella formula»: l'elenco dei campi citabili con la
 * sintassi `[chiave]`, con ricerca; il clic scrive il riferimento dove si trova il
 * cursore nella formula. Lo stesso pannello serve all'editor Admin e al wizard import.
 */
export function AiutoFormula({
  riferimenti,
  isLoading,
  onInserisci,
}: {
  riferimenti: Colonna[]
  isLoading: boolean
  onInserisci: (chiave: string) => void
}) {
  const [cerca, setCerca] = useState('')
  const lista = useMemo(() => {
    const q = cerca.trim().toLowerCase()
    return q
      ? riferimenti.filter(
          (r) => r.key.toLowerCase().includes(q) || r.label.toLowerCase().includes(q)
        )
      : riferimenti
  }, [riferimenti, cerca])

  if (isLoading)
    return (
      <p className='rounded-md border bg-muted/40 p-3 text-sm text-muted-foreground'>
        Elenco dei campi in caricamento…
      </p>
    )
  return (
    <div className='grid gap-2 rounded-md border bg-muted/40 p-2'>
      <p className='px-1 text-xs text-muted-foreground'>
        Un campo si cita nella formula con la sua chiave fra parentesi quadre:
        clicca un campo per scriverlo dove si trova il cursore.
      </p>
      <Input
        aria-label='Cerca un campo da citare nella formula'
        placeholder='Cerca un campo…'
        value={cerca}
        onChange={(e) => setCerca(e.target.value)}
        className='h-8'
      />
      <div
        aria-label='Campi utilizzabili nella formula'
        className='grid max-h-44 gap-0.5 overflow-y-auto'
      >
        {lista.map((r) => (
          <button
            key={r.key}
            type='button'
            onClick={() => onInserisci(r.key)}
            className='flex items-center justify-between gap-3 rounded px-1.5 py-1 text-sm text-left hover:bg-accent'
          >
            <span className='truncate'>{r.label}</span>
            <code className='shrink-0 font-mono text-xs text-muted-foreground'>
              [{r.key}]
            </code>
          </button>
        ))}
        {lista.length === 0 && (
          <p className='px-1.5 py-1 text-xs text-muted-foreground'>
            Nessun campo corrisponde alla ricerca.
          </p>
        )}
      </div>
    </div>
  )
}

/** Scrive `[chiave]` nel testo dove si trova il cursore, mantenendo il fuoco. */
// eslint-disable-next-line react-refresh/only-export-components
export function inserisciAlCursore(
  ta: HTMLTextAreaElement | null,
  testo: string,
  chiave: string,
  setTesto: (v: string) => void
) {
  const frammento = `[${chiave}]`
  if (!ta) {
    setTesto(testo + frammento)
    return
  }
  const inizio = ta.selectionStart ?? ta.value.length
  const fine = ta.selectionEnd ?? inizio
  setTesto(ta.value.slice(0, inizio) + frammento + ta.value.slice(fine))
  requestAnimationFrame(() => {
    ta.focus()
    const pos = inizio + frammento.length
    ta.setSelectionRange(pos, pos)
  })
}

/** Formattazione condivisa da tabelle e grafici: nessuna libreria di grafici qui, così la Home non carica recharts. */

export const MAX_CATEGORIE = 12

/** Categorie 1–3 della palette validata (tema chiaro/scuro in theme.css); oltre, i grafici mostrano «Altri» in neutro. */
export const COLORI = ['var(--viz-1)', 'var(--viz-2)', 'var(--viz-3)']
export const COLORE_ALTRI = 'var(--viz-altri)'

export const numero = new Intl.NumberFormat('it-IT', {
  maximumFractionDigits: 2,
})

/** Etichetta del gruppo: i valori delle dimensioni (d0..d2) uniti da « · ». */
export function nomeGruppo(riga: Record<string, unknown>, n: number): string {
  return Array.from({ length: n }, (_, i) =>
    formattaDimensione(riga[`d${i}`])
  ).join(' · ')
}

export function formattaDimensione(v: unknown): string {
  if (v === null || v === undefined || v === '') return '(vuoto)'
  if (typeof v === 'boolean') return v ? 'Sì' : 'No'
  return String(v)
}

export const formattaValore = (v: unknown) =>
  typeof v === 'number' ? numero.format(v) : '—'

const NOMI_FUNZIONE: Record<string, string> = {
  COUNT: 'Conteggio',
  SUM: 'Somma',
  AVG: 'Media',
  MIN: 'Minimo',
  MAX: 'Massimo',
}

/** «SUM Fatturato» → «Somma Fatturato»: l'API restituisce il nome della funzione, qui si mostra in italiano. */
export function etichettaMisura(l: string) {
  const m = /^(COUNT|SUM|AVG|MIN|MAX)\b\s*(.*)$/.exec(l)
  return m ? `${NOMI_FUNZIONE[m[1]]}${m[2] ? ` ${m[2]}` : ''}` : l
}

/**
 * Valori di default dei campi Data: oltre a una data fissa possono essere una funzione, valutata quando si apre il
 * form di un nuovo record (es. TODAY = la data di oggi). Il server salva il token canonico; qui si valuta in data locale.
 * Deve restare allineato a `ValoriCampo.FunzioniData` del backend.
 */
export const funzioniData = [
  ['TODAY', 'Oggi'],
  ['YESTERDAY', 'Ieri'],
  ['TOMORROW', 'Domani'],
  ['LAST_WEEK', 'Una settimana fa'],
  ['NEXT_WEEK', 'Tra una settimana'],
  ['LAST_MONTH', 'Un mese fa'],
  ['NEXT_MONTH', 'Tra un mese'],
  ['LAST_YEAR', 'Un anno fa'],
  ['NEXT_YEAR', 'Tra un anno'],
  ['START_OF_WEEK', 'Inizio settimana (lunedì)'],
  ['END_OF_WEEK', 'Fine settimana (domenica)'],
  ['START_OF_MONTH', 'Inizio mese'],
  ['END_OF_MONTH', 'Fine mese'],
  ['START_OF_YEAR', 'Inizio anno'],
  ['END_OF_YEAR', 'Fine anno'],
] as const

export const SCARTO_MASSIMO_GIORNI = 3650

const NOMI = new Set<string>(funzioniData.map(([n]) => n))
const SCARTO = /^TODAY([+-])(\d{1,4})$/

/** Token canonico se `valore` è una funzione di data valida (case-insensitive, spazi ignorati), altrimenti null. */
export function normalizzaFunzioneData(
  valore: string | null | undefined
): string | null {
  const v = (valore ?? '').replace(/\s+/g, '').toUpperCase()
  if (!v) return null
  if (NOMI.has(v)) return v
  const m = SCARTO.exec(v)
  if (m) {
    const n = Number(m[2])
    if (n > 0 && n <= SCARTO_MASSIMO_GIORNI) return `TODAY${m[1]}${n}`
  }
  return null
}

const due = (n: number) => String(n).padStart(2, '0')
export const isoLocale = (d: Date) =>
  `${d.getFullYear()}-${due(d.getMonth() + 1)}-${due(d.getDate())}`

function giorni(d: Date, n: number) {
  return new Date(d.getFullYear(), d.getMonth(), d.getDate() + n)
}

/** Somma mesi senza sforare il mese di arrivo (31 gen + 1 mese = 28/29 feb). */
function mesi(d: Date, n: number) {
  const primo = new Date(d.getFullYear(), d.getMonth() + n, 1)
  const ultimo = new Date(
    primo.getFullYear(),
    primo.getMonth() + 1,
    0
  ).getDate()
  return new Date(
    primo.getFullYear(),
    primo.getMonth(),
    Math.min(d.getDate(), ultimo)
  )
}

/** Data ISO (yyyy-MM-dd) di una funzione di data rispetto a `oggi`, o null se non è una funzione valida. */
export function valutaFunzioneData(
  valore: string | null | undefined,
  oggi: Date = new Date()
): string | null {
  const f = normalizzaFunzioneData(valore)
  if (!f) return null
  const t = new Date(oggi.getFullYear(), oggi.getMonth(), oggi.getDate())
  const lunedi = giorni(t, -((t.getDay() + 6) % 7))
  const d = (() => {
    switch (f) {
      case 'TODAY':
        return t
      case 'YESTERDAY':
        return giorni(t, -1)
      case 'TOMORROW':
        return giorni(t, 1)
      case 'LAST_WEEK':
        return giorni(t, -7)
      case 'NEXT_WEEK':
        return giorni(t, 7)
      case 'LAST_MONTH':
        return mesi(t, -1)
      case 'NEXT_MONTH':
        return mesi(t, 1)
      case 'LAST_YEAR':
        return mesi(t, -12)
      case 'NEXT_YEAR':
        return mesi(t, 12)
      case 'START_OF_WEEK':
        return lunedi
      case 'END_OF_WEEK':
        return giorni(lunedi, 6)
      case 'START_OF_MONTH':
        return new Date(t.getFullYear(), t.getMonth(), 1)
      case 'END_OF_MONTH':
        return new Date(t.getFullYear(), t.getMonth() + 1, 0)
      case 'START_OF_YEAR':
        return new Date(t.getFullYear(), 0, 1)
      case 'END_OF_YEAR':
        return new Date(t.getFullYear(), 11, 31)
      default: {
        const m = SCARTO.exec(f)!
        return giorni(t, (m[1] === '-' ? -1 : 1) * Number(m[2]))
      }
    }
  })()
  return isoLocale(d)
}

/** Valore da precompilare nel form: le funzioni di data diventano la data di oggi-relativa, il resto resta com'è. */
export function risolviDefault(
  tipo: string,
  valore: string,
  oggi: Date = new Date()
): string {
  return tipo === 'Data' ? (valutaFunzioneData(valore, oggi) ?? valore) : valore
}

/** Descrizione leggibile: «Oggi», «Oggi + 30 giorni», altrimenti null. */
export function etichettaFunzioneData(
  valore: string | null | undefined
): string | null {
  const f = normalizzaFunzioneData(valore)
  if (!f) return null
  const nota = funzioniData.find(([n]) => n === f)
  if (nota) return nota[1]
  const m = SCARTO.exec(f)!
  return `Oggi ${m[1] === '-' ? '−' : '+'} ${m[2]} giorni`
}

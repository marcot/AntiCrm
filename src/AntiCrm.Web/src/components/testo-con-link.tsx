import type { ReactNode } from 'react'

/**
 * Riconosce gli indirizzi dentro un testo: URL completi, "www.…" e domini con eventuale percorso
 * (es. `https://www.linkedin.com/company/x/`, `paprika-software.it`).
 */
const URL_REGEX = /(https?:\/\/[^\s<>"']+|\b(?:www\.)?[a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,}(?:\/[^\s<>"']*)?)/gi
/** Punteggiatura di fine frase da non includere nell'indirizzo. */
const CODA = /[.,;:!?)\]]+$/

const hrefDi = (indirizzo: string) => (/^https?:\/\//i.test(indirizzo) ? indirizzo : `https://${indirizzo}`)

/**
 * Testo con gli indirizzi trasformati in link che si aprono in una nuova finestra: serve a verificare
 * i link proposti (pagina LinkedIn, sito, fonti) prima di applicare una Proposta o fidarsi di un esito.
 */
export function TestoConLink({ testo, className }: { testo: string | null | undefined; className?: string }) {
  if (!testo) return null
  const pezzi: ReactNode[] = []
  let ultimo = 0
  for (const m of testo.matchAll(URL_REGEX)) {
    const inizio = m.index ?? 0
    let indirizzo = m[0]
    const coda = CODA.exec(indirizzo)?.[0] ?? ''
    if (coda) indirizzo = indirizzo.slice(0, -coda.length)
    if (indirizzo.length === 0) continue
    if (inizio > ultimo) pezzi.push(testo.slice(ultimo, inizio))
    pezzi.push(
      <a
        key={`${inizio}-${indirizzo}`}
        href={hrefDi(indirizzo)}
        target='_blank'
        rel='noreferrer noopener'
        className='text-primary underline decoration-primary/50 underline-offset-2 [overflow-wrap:anywhere] hover:decoration-primary'
      >
        {indirizzo}
        <span className='sr-only'> (apre una nuova finestra)</span>
      </a>
    )
    pezzi.push(coda)
    ultimo = inizio + m[0].length
  }
  if (ultimo < testo.length) pezzi.push(testo.slice(ultimo))
  return <span className={className}>{pezzi}</span>
}

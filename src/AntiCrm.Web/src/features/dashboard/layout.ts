import { MAX_PER_RIGA, MAX_RIGHE, type Componente } from './api'

export type Direzione = 'su' | 'giu' | 'sinistra' | 'destra'

const senzaVuote = (righe: Componente[][]) => righe.filter((r) => r.length > 0)

/** Aggiunge il componente alla riga indicata (in coda) o, senza riga, in una riga nuova in fondo. */
export function aggiungi(
  righe: Componente[][],
  c: Componente,
  riga?: number
): Componente[][] {
  if (riga === undefined)
    return righe.length >= MAX_RIGHE ? righe : [...righe, [c]]
  return righe.map((r, i) =>
    i === riga && r.length < MAX_PER_RIGA ? [...r, c] : r
  )
}

export function sostituisci(
  righe: Componente[][],
  r: number,
  i: number,
  c: Componente
): Componente[][] {
  return righe.map((riga, ri) =>
    ri === r ? riga.map((x, ci) => (ci === i ? c : x)) : riga
  )
}

export function rimuovi(
  righe: Componente[][],
  r: number,
  i: number
): Componente[][] {
  return senzaVuote(
    righe.map((riga, ri) =>
      ri === r ? riga.filter((_, ci) => ci !== i) : riga
    )
  )
}

/** Se il componente può andare in quella direzione (le righe piene e i bordi lo impediscono). */
export function puoSpostare(
  righe: Componente[][],
  r: number,
  i: number,
  d: Direzione
): boolean {
  const riga = righe[r]
  if (!riga) return false
  switch (d) {
    case 'sinistra':
      return i > 0
    case 'destra':
      return i < riga.length - 1
    case 'su':
      if (r === 0) return righe.length < MAX_RIGHE // crea una riga nuova in cima
      return righe[r - 1].length <= MAX_PER_RIGA // se piena, si fa lo scambio
    case 'giu':
      if (r === righe.length - 1)
        return righe.length < MAX_RIGHE // crea una riga nuova in fondo
      return righe[r + 1].length <= MAX_PER_RIGA // se piena, si fa lo scambio
  }
}

/** Sposta un componente: a sinistra/destra nella riga, su/giù verso la riga adiacente (o una riga nuova ai bordi). */
export function sposta(
  righe: Componente[][],
  r: number,
  i: number,
  d: Direzione
): Componente[][] {
  if (!puoSpostare(righe, r, i, d)) return righe
  const copia = righe.map((riga) => [...riga])
  const [c] = copia[r].splice(i, 1)
  if (d === 'sinistra' || d === 'destra') {
    copia[r].splice(d === 'sinistra' ? i - 1 : i + 1, 0, c)
    return copia
  }
  const verso = d === 'su' ? r - 1 : r + 1
  if (verso < 0) return senzaVuote([[c], ...copia])
  if (verso >= copia.length) return senzaVuote([...copia, [c]])
  const rigaDest = copia[verso]
  if (rigaDest.length < MAX_PER_RIGA) {
    rigaDest.push(c)
  } else {
    // La riga di destinazione è piena: scambia con l'ultimo componente
    const ultimo = rigaDest.pop()!
    copia[r].push(ultimo)
    rigaDest.push(c)
  }
  return senzaVuote(copia)
}

/** Espande il componente in (r, i) all'intera riga.
 *
 * Il componente prende tutta la larghezza; gli altri componenti della
 * stessa riga scendono in una nuova riga subito sotto. Le righe originali
 * sotto restano invariate. I restanti che non entrano in una riga
 * (MAX_PER_RIGA) vengono rimossi.
 */
export function espandiAPienoRiga(
  righe: Componente[][],
  r: number,
  i: number
): Componente[][] {
  if (r < 0 || r >= righe.length) return righe
  const riga = righe[r]
  if (i < 0 || i >= riga.length) return righe

  // 1) righe sopra → invariate
  const sopra = righe.slice(0, r)

  // 2) target con flag pienoRiga
  const target = righe[r][i]
  target.pienoRiga = true
  const restanti = riga.filter((_, ci) => ci !== i)

  // 3) righe sotto originali → invariate
  const sottoOriginale = righe.slice(r + 1)

  // 4) i restanti in una nuova riga (solo il primo MAX_PER_RIGA)
  const nuovaRiga = restanti.slice(0, MAX_PER_RIGA)

  return senzaVuote([...sopra, [target], nuovaRiga, ...sottoOriginale])
}

/** Contrai un componente pieno-riga: rimuove il flag e restituisce la griglia senza quella riga (se vuota dopo). */
export function contraiDaPienoRiga(
  righe: Componente[][],
  r: number,
  i: number
): Componente[][] {
  if (r < 0 || r >= righe.length) return righe
  const riga = righe[r]
  if (i < 0 || i >= riga.length) return righe
  const copia = righe.map((row) => [...row])
  copia[r][i].pienoRiga = false
  return senzaVuote(copia)
}

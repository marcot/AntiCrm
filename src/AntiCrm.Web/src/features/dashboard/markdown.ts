/**
 * Markdown minimo per i componenti di testo della Dashboard: titoli (#, ##, ###), paragrafi, elenchi puntati e
 * numerati, citazioni, linea orizzontale, **grassetto**, *corsivo*, `codice` e [link](https://…). Non produce mai HTML:
 * restituisce un albero che il componente React rende come elementi, quindi nessun testo scritto dall'utente
 * può inserire markup o script. I link ammessi sono solo http, https e mailto.
 */
export type Inline =
  | { t: 'testo'; v: string }
  | { t: 'grassetto' | 'corsivo'; v: Inline[] }
  | { t: 'codice'; v: string }
  | { t: 'link'; href: string; v: Inline[] }
  | { t: 'a-capo' }

export type Blocco =
  | { t: 'titolo'; livello: 1 | 2 | 3; v: Inline[] }
  | { t: 'paragrafo'; v: Inline[] }
  | { t: 'elenco'; ordinato: boolean; voci: Inline[][] }
  | { t: 'citazione'; v: Inline[] }
  | { t: 'linea' }

const LINK_AMMESSO = /^(https?:\/\/|mailto:)/i

const INLINE =
  /(\*\*(?=\S)(.+?)(?<=\S)\*\*|\*(?=\S)([^*\n]+?)(?<=\S)\*|_(?=\S)([^_\n]+?)(?<=\S)_|`([^`\n]+)`|\[([^\]\n]+)\]\(([^)\s]+)\))/

export function inline(testo: string): Inline[] {
  const out: Inline[] = []
  let resto = testo
  while (resto.length > 0) {
    const m = INLINE.exec(resto)
    if (!m) {
      out.push({ t: 'testo', v: resto })
      break
    }
    if (m.index > 0) out.push({ t: 'testo', v: resto.slice(0, m.index) })
    if (m[2] !== undefined) out.push({ t: 'grassetto', v: inline(m[2]) })
    else if (m[3] !== undefined) out.push({ t: 'corsivo', v: inline(m[3]) })
    else if (m[4] !== undefined) out.push({ t: 'corsivo', v: inline(m[4]) })
    else if (m[5] !== undefined) out.push({ t: 'codice', v: m[5] })
    else if (LINK_AMMESSO.test(m[7]))
      out.push({ t: 'link', href: m[7], v: inline(m[6]) })
    // Un link con indirizzo non ammesso (javascript:, data:…) resta testo semplice, non cliccabile.
    else out.push({ t: 'testo', v: m[0] })
    resto = resto.slice(m.index + m[0].length)
  }
  return out
}

/** Righe di un paragrafo unite con un «a capo» visibile, come si scrive. */
function conACapo(righe: string[]): Inline[] {
  const out: Inline[] = []
  righe.forEach((r, i) => {
    if (i > 0) out.push({ t: 'a-capo' })
    out.push(...inline(r))
  })
  return out
}

export function parseMarkdown(sorgente: string): Blocco[] {
  const righe = sorgente.replace(/\r\n?/g, '\n').split('\n')
  const blocchi: Blocco[] = []
  let i = 0
  while (i < righe.length) {
    const riga = righe[i]
    if (riga.trim() === '') {
      i++
      continue
    }
    const titolo = /^(#{1,3})\s+(.+?)\s*#*\s*$/.exec(riga)
    if (titolo) {
      blocchi.push({
        t: 'titolo',
        livello: titolo[1].length as 1 | 2 | 3,
        v: inline(titolo[2]),
      })
      i++
      continue
    }
    if (/^\s*([-*_])(\s*\1){2,}\s*$/.test(riga)) {
      blocchi.push({ t: 'linea' })
      i++
      continue
    }
    if (/^>\s?/.test(riga)) {
      const q: string[] = []
      while (i < righe.length && /^>\s?/.test(righe[i]))
        q.push(righe[i++].replace(/^>\s?/, ''))
      blocchi.push({ t: 'citazione', v: conACapo(q) })
      continue
    }
    const puntato = /^\s*[-*+]\s+(.*)$/
    const numerato = /^\s*\d+[.)]\s+(.*)$/
    const regola = puntato.test(riga)
      ? puntato
      : numerato.test(riga)
        ? numerato
        : null
    if (regola) {
      const voci: Inline[][] = []
      while (i < righe.length && regola.test(righe[i]))
        voci.push(inline(regola.exec(righe[i++])![1]))
      blocchi.push({ t: 'elenco', ordinato: regola === numerato, voci })
      continue
    }
    const p: string[] = []
    while (
      i < righe.length &&
      righe[i].trim() !== '' &&
      !/^(#{1,3}\s|>\s?|\s*[-*+]\s+|\s*\d+[.)]\s+)/.test(righe[i])
    )
      p.push(righe[i++])
    blocchi.push({ t: 'paragrafo', v: conACapo(p) })
  }
  return blocchi
}

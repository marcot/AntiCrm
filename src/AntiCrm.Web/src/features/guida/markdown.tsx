import { Fragment, type ReactNode } from 'react'
import { cn } from '@/lib/utils'

/** Ancora di un titolo, con le stesse regole di GitHub: minuscolo, punteggiatura tolta, spazi in trattini. */
export function slug(titolo: string) {
  return titolo
    .toLowerCase()
    .replace(/[^\p{L}\p{N}\s_-]/gu, '')
    .trim()
    .replace(/\s+/g, '-')
}

/** Link a un file del repository: dentro l'app non esiste, si apre su GitHub. */
const suGitHub = (percorso: string) =>
  // I link della guida sono relativi a docs/user-guide.md, come li risolve GitHub.
  new URL(percorso, 'https://github.com/marcot/AntiCrm/blob/public/docs/user-guide.md').toString()

/** Formattazione in linea: codice, grassetto, corsivo, link (anche annidati). */
function inLinea(testo: string, chiave: string): ReactNode[] {
  const pezzi: ReactNode[] = []
  const pattern =
    /(`[^`]+`)|(\*\*[\s\S]+?\*\*)|(\*[^*\n]+\*)|(\[[^\]]+\]\([^)]+\))/
  let resto = testo
  let n = 0
  while (resto.length > 0) {
    const m = pattern.exec(resto)
    if (!m) {
      pezzi.push(resto)
      break
    }
    if (m.index > 0) pezzi.push(resto.slice(0, m.index))
    const token = m[0]
    const k = `${chiave}-${n++}`
    if (token.startsWith('`')) {
      pezzi.push(
        <code
          key={k}
          className='rounded bg-muted px-1 py-0.5 font-mono text-[0.85em]'
        >
          {token.slice(1, -1)}
        </code>
      )
    } else if (token.startsWith('**')) {
      pezzi.push(<strong key={k}>{inLinea(token.slice(2, -2), k)}</strong>)
    } else if (token.startsWith('*')) {
      pezzi.push(<em key={k}>{inLinea(token.slice(1, -1), k)}</em>)
    } else {
      const link = /^\[([^\]]+)\]\(([^)]+)\)$/.exec(token)!
      const [, etichetta, destinazione] = link
      const href = destinazione!.startsWith('#')
        ? destinazione
        : /^https?:/.test(destinazione!)
          ? destinazione
          : suGitHub(destinazione!)
      const esterno = !href.startsWith('#')
      pezzi.push(
        <a
          key={k}
          href={href}
          className='text-primary underline-offset-2 hover:underline'
          {...(esterno ? { target: '_blank', rel: 'noreferrer noopener' } : {})}
        >
          {inLinea(etichetta!, k)}
        </a>
      )
    }
    resto = resto.slice(m.index + token.length)
  }
  return pezzi
}

type Blocco =
  | { tipo: 'titolo'; livello: number; testo: string }
  | { tipo: 'paragrafo'; testo: string }
  | { tipo: 'lista'; ordinata: boolean; voci: string[] }
  | { tipo: 'tabella'; intestazioni: string[]; righe: string[][] }
  | { tipo: 'codice'; testo: string }

/** Markdown minimo: titoli, paragrafi, liste, tabelle e blocchi di codice — quanto basta a un manuale. */
function blocchi(markdown: string): Blocco[] {
  const righe = markdown.replace(/\r\n/g, '\n').split('\n')
  const fuori: Blocco[] = []
  let i = 0
  const celleTabella = (r: string) =>
    r
      .trim()
      .replace(/^\||\|$/g, '')
      .split('|')
      .map((c) => c.trim())

  while (i < righe.length) {
    const riga = righe[i]!
    if (riga.trim() === '') {
      i++
      continue
    }
    if (riga.trimStart().startsWith('```')) {
      const corpo: string[] = []
      i++
      while (i < righe.length && !righe[i]!.trimStart().startsWith('```'))
        corpo.push(righe[i++]!)
      i++
      fuori.push({ tipo: 'codice', testo: corpo.join('\n') })
      continue
    }
    const titolo = /^(#{1,6})\s+(.*)$/.exec(riga)
    if (titolo) {
      fuori.push({
        tipo: 'titolo',
        livello: titolo[1]!.length,
        testo: titolo[2]!.trim(),
      })
      i++
      continue
    }
    if (riga.trimStart().startsWith('|')) {
      const tutte: string[][] = []
      while (i < righe.length && righe[i]!.trimStart().startsWith('|'))
        tutte.push(celleTabella(righe[i++]!))
      const intestazioni = tutte[0] ?? []
      const corpo = tutte
        .slice(1)
        .filter((r) => !r.every((c) => /^-{2,}$/.test(c.replace(/:/g, ''))))
      fuori.push({ tipo: 'tabella', intestazioni, righe: corpo })
      continue
    }
    if (/^\s*[-*]\s+/.test(riga)) {
      const voci: string[] = []
      while (i < righe.length && /^\s*[-*]\s+/.test(righe[i]!)) {
        voci.push(righe[i]!.replace(/^\s*[-*]\s+/, ''))
        i++
        // Continuazione di una voce lunga: riga indentata che non apre un'altra voce.
        while (
          i < righe.length &&
          /^\s{2,}\S/.test(righe[i]!) &&
          !/^\s*[-*]\s+/.test(righe[i]!)
        )
          voci[voci.length - 1] += ' ' + righe[i++]!.trim()
      }
      fuori.push({ tipo: 'lista', ordinata: false, voci })
      continue
    }
    if (/^\s*\d+\.\s+/.test(riga)) {
      const voci: string[] = []
      while (i < righe.length && /^\s*\d+\.\s+/.test(righe[i]!)) {
        voci.push(righe[i]!.replace(/^\s*\d+\.\s+/, ''))
        i++
        while (
          i < righe.length &&
          /^\s{2,}\S/.test(righe[i]!) &&
          !/^\s*\d+\.\s+/.test(righe[i]!)
        )
          voci[voci.length - 1] += ' ' + righe[i++]!.trim()
      }
      fuori.push({ tipo: 'lista', ordinata: true, voci })
      continue
    }
    const paragrafo: string[] = []
    while (
      i < righe.length &&
      righe[i]!.trim() !== '' &&
      !/^\s*([-*]\s+|\d+\.\s+|\||#{1,6}\s|```)/.test(righe[i]!)
    )
      paragrafo.push(righe[i++]!.trim())
    if (paragrafo.length > 0)
      fuori.push({ tipo: 'paragrafo', testo: paragrafo.join(' ') })
  }
  return fuori
}

const stileTitolo: Record<number, string> = {
  1: 'mt-10 mb-3 text-2xl font-semibold tracking-tight',
  2: 'mt-10 mb-3 text-2xl font-semibold tracking-tight',
  3: 'mt-8 mb-2 text-lg font-semibold',
  4: 'mt-6 mb-2 font-semibold',
}

export function Markdown({
  testo,
  className,
}: {
  testo: string
  className?: string
}) {
  const lista = blocchi(testo)
  return (
    <div className={cn('text-sm leading-relaxed', className)}>
      {lista.map((b, i) => {
        switch (b.tipo) {
          case 'titolo':
            return b.livello <= 3 ? (
              <h2
                key={i}
                id={slug(b.testo)}
                className={cn(stileTitolo[b.livello], 'scroll-mt-24')}
              >
                {inLinea(b.testo, `t${i}`)}
              </h2>
            ) : (
              <h3
                key={i}
                id={slug(b.testo)}
                className={cn(stileTitolo[b.livello], 'scroll-mt-24')}
              >
                {inLinea(b.testo, `t${i}`)}
              </h3>
            )
          case 'paragrafo':
            return (
              <p key={i} className='my-3 max-w-3xl'>
                {inLinea(b.testo, `p${i}`)}
              </p>
            )
          case 'lista':
            return b.ordinata ? (
              <ol
                key={i}
                className='my-3 ms-5 grid max-w-3xl list-decimal gap-1.5 text-muted-foreground'
              >
                {b.voci.map((v, j) => (
                  <li key={j}>{inLinea(v, `l${i}-${j}`)}</li>
                ))}
              </ol>
            ) : (
              <ul
                key={i}
                className='my-3 ms-5 grid max-w-3xl list-disc gap-1.5 text-muted-foreground'
              >
                {b.voci.map((v, j) => (
                  <li key={j}>{inLinea(v, `l${i}-${j}`)}</li>
                ))}
              </ul>
            )
          case 'tabella':
            return (
              <div key={i} className='my-4 overflow-x-auto rounded-md border'>
                <table className='w-full text-sm'>
                  <thead className='bg-muted/50'>
                    <tr>
                      {b.intestazioni.map((h, j) => (
                        <th
                          key={j}
                          scope='col'
                          className='border-b px-3 py-2 text-start font-medium'
                        >
                          {inLinea(h, `th${i}-${j}`)}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {b.righe.map((r, j) => (
                      <tr key={j} className='border-b last:border-0'>
                        {r.map((c, k) => (
                          <td
                            key={k}
                            className='px-3 py-2 align-top text-muted-foreground'
                          >
                            {inLinea(c, `td${i}-${j}-${k}`)}
                          </td>
                        ))}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )
          case 'codice':
            return (
              <pre
                key={i}
                className='my-4 overflow-x-auto rounded-md bg-muted p-3 text-xs'
              >
                <code>{b.testo}</code>
              </pre>
            )
          default:
            return <Fragment key={i} />
        }
      })}
    </div>
  )
}

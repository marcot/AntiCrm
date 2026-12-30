import type { ReactNode } from 'react'
import { cn } from '@/lib/utils'
import { parseMarkdown, type Blocco, type Inline } from './markdown'

function Righe({ nodi }: { nodi: Inline[] }): ReactNode {
  return nodi.map((n, i) => {
    switch (n.t) {
      case 'testo':
        return n.v
      case 'a-capo':
        return <br key={i} />
      case 'grassetto':
        return (
          <strong key={i} className='font-semibold'>
            <Righe nodi={n.v} />
          </strong>
        )
      case 'corsivo':
        return (
          <em key={i}>
            <Righe nodi={n.v} />
          </em>
        )
      case 'codice':
        return (
          <code
            key={i}
            className='rounded-sm bg-muted px-1 py-0.5 font-mono text-[0.85em]'
          >
            {n.v}
          </code>
        )
      case 'link':
        return (
          <a
            key={i}
            href={n.href}
            target='_blank'
            rel='noreferrer noopener'
            className='text-primary underline-offset-2 hover:underline'
          >
            <Righe nodi={n.v} />
          </a>
        )
    }
  })
}

function BloccoTesto({ b }: { b: Blocco }) {
  switch (b.t) {
    case 'titolo':
      // Sotto il titolo della pagina (h1) e quello del riquadro (h2): «#» è un h2, «##» un h3, «###» un h4.
      return b.livello === 1 ? (
        <h2 className='text-2xl leading-tight font-semibold tracking-tight text-balance'>
          <Righe nodi={b.v} />
        </h2>
      ) : b.livello === 2 ? (
        <h3 className='text-lg leading-snug font-semibold text-balance'>
          <Righe nodi={b.v} />
        </h3>
      ) : (
        <h4 className='text-sm font-semibold'>
          <Righe nodi={b.v} />
        </h4>
      )
    case 'paragrafo':
      return (
        <p className='max-w-prose text-sm leading-relaxed'>
          <Righe nodi={b.v} />
        </p>
      )
    case 'elenco': {
      const Tag = b.ordinato ? 'ol' : 'ul'
      return (
        <Tag
          className={cn(
            'max-w-prose ps-5 text-sm leading-relaxed',
            b.ordinato ? 'list-decimal' : 'list-disc'
          )}
        >
          {b.voci.map((v, i) => (
            <li key={i}>
              <Righe nodi={v} />
            </li>
          ))}
        </Tag>
      )
    }
    case 'citazione':
      return (
        <blockquote className='max-w-prose rounded-md bg-muted/60 px-3 py-2 text-sm leading-relaxed text-muted-foreground'>
          <Righe nodi={b.v} />
        </blockquote>
      )
    case 'linea':
      return <hr className='border-border' />
  }
}

/** Rende il Markdown dei componenti di testo come elementi React: nessun HTML scritto dall'utente arriva mai alla pagina. */
export function TestoMarkdown({
  testo,
  className,
}: {
  testo: string
  className?: string
}) {
  const blocchi = parseMarkdown(testo)
  if (blocchi.length === 0) return null
  return (
    <div className={cn('grid gap-3', className)}>
      {blocchi.map((b, i) => (
        <BloccoTesto key={i} b={b} />
      ))}
    </div>
  )
}

import { Check, Minus } from 'lucide-react'
import type { Colonna } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { cn } from '@/lib/utils'
import { coloriEvidenza } from './catalogo'
import { CopiaEmail } from './copia-email'
import { QualificaBadge } from './qualifica-badge'

const esitiEmail: Record<string, string> = {
  safe: 'text-green-700 dark:text-green-400',
  invalid: 'text-red-700 dark:text-red-400',
  risky: 'text-amber-700 dark:text-amber-400',
  'catch-all': 'text-amber-700 dark:text-amber-400',
}

/** Un campo con colore di evidenza mostra il valore come un badge colorato (solo se è quello indicato, quando il colore è legato a un valore); il vuoto resta «—». */
export function Cella({
  col,
  value,
  nomeUtente,
  mostraCopia = true,
}: {
  col: Colonna
  value: unknown
  nomeUtente: (id: unknown) => string
  mostraCopia?: boolean
}) {
  const contenuto = (
    <ContenutoCella
      col={col}
      value={value}
      nomeUtente={nomeUtente}
      mostraCopia={mostraCopia}
    />
  )
  if (!col.evidenza || value === null || value === undefined || value === '')
    return contenuto
  if (
    col.evidenzaSeValore &&
    String(value).trim().toLowerCase() !==
      col.evidenzaSeValore.trim().toLowerCase()
  )
    return contenuto
  return (
    <span
      className={cn(
        'inline-flex max-w-full items-center rounded-md border px-2 py-0.5 font-medium',
        coloriEvidenza[col.evidenza] ?? coloriEvidenza.slate
      )}
    >
      {contenuto}
    </span>
  )
}

function ContenutoCella({
  col,
  value,
  nomeUtente,
  mostraCopia,
}: {
  col: Colonna
  value: unknown
  nomeUtente: (id: unknown) => string
  mostraCopia: boolean
}) {
  if (value === null || value === undefined || value === '')
    return (
      <span className='text-muted-foreground' aria-label='vuoto'>
        —
      </span>
    )
  if (col.key === 'qualifica' || col.key === 'azienda.qualifica')
    return <QualificaBadge nome={String(value)} />
  switch (col.tipo) {
    case 'Email':
      return (
        <span className='inline-flex max-w-full items-center gap-1'>
          <span className='max-w-80 truncate'>{String(value)}</span>
          {mostraCopia && <CopiaEmail email={String(value)} />}
        </span>
      )
    case 'Numero':
      return <span className='tabular-nums'>{formatNumero(value)}</span>
    case 'Data':
      return (
        <span className='whitespace-nowrap tabular-nums'>
          {formatDataOra(value)}
        </span>
      )
    case 'Booleano':
      return value ? (
        <Check className='size-4' aria-label='Sì' />
      ) : (
        <Minus className='size-4 text-muted-foreground' aria-label='No' />
      )
    case 'Utente':
      return <span className='whitespace-nowrap'>{nomeUtente(value)}</span>
    case 'Url': {
      const s = String(value)
      const href = /^https?:\/\//i.test(s) ? s : `https://${s}`
      return (
        <a
          href={href}
          target='_blank'
          rel='noreferrer noopener'
          className='block max-w-64 truncate text-primary underline-offset-2 hover:underline'
          onClick={(e) => e.stopPropagation()}
        >
          {s.replace(/^https?:\/\/(www\.)?/i, '')}
        </a>
      )
    }
    case 'TestoLungo':
      return (
        <span className='line-clamp-2 block max-w-96'>{String(value)}</span>
      )
    default:
      if (col.key === 'esitoVerificaEmail')
        return (
          <span className={esitiEmail[String(value)] ?? ''}>
            {String(value)}
          </span>
        )
      return <span className='block max-w-80 truncate'>{String(value)}</span>
  }
}

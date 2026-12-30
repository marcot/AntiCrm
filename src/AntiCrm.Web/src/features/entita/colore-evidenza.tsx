import type { ReactNode } from 'react'
import { cn } from '@/lib/utils'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { coloriEvidenza, nomiColori } from './catalogo'

/** Colore di evidenza di un campo: «Predefinito» (null) lascia l'aspetto standard nelle liste. */
export function SelettoreColoreEvidenza({
  id,
  value,
  onChange,
}: {
  id: string
  value: string | null | undefined
  onChange: (colore: string | null) => void
}) {
  return (
    <Select
      value={value || 'predefinito'}
      onValueChange={(v) => onChange(v === 'predefinito' ? null : v)}
    >
      <SelectTrigger id={id} className='w-52'>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value='predefinito'>Predefinito</SelectItem>
        {Object.entries(nomiColori).map(([chiave, nome]) => (
          <SelectItem key={chiave} value={chiave}>
            <span className='flex items-center gap-2'>
              <span
                className={cn(
                  'size-3 rounded-full border',
                  coloriEvidenza[chiave]
                )}
                aria-hidden
              />
              {nome}
            </span>
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

/** Il contenuto come badge colorato se il campo ha un colore di evidenza; altrimenti invariato. */
export function BadgeEvidenza({ colore, children }: { colore: string | null | undefined; children: ReactNode }) {
  if (!colore) return <>{children}</>
  return (
    <span className={cn('inline-flex max-w-full items-center rounded-md border px-2 py-0.5 font-medium', coloriEvidenza[colore] ?? coloriEvidenza.slate)}>
      {children}
    </span>
  )
}

import { useMemo, useState } from 'react'
import { useI18n } from '@/i18n/provider'
import { ArrowDown, ArrowUp, Columns3, RotateCcw } from 'lucide-react'
import type { Colonna } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from '@/components/ui/popover'
import { ScrollArea } from '@/components/ui/scroll-area'

/** Scelta e ordine delle colonne visibili (US-22). */
export function ColonnePicker({
  colonne,
  visibili,
  onChange,
}: {
  colonne: Colonna[]
  visibili: string[]
  onChange: (cols: string[]) => void
}) {
  const { t } = useI18n()
  const [cerca, setCerca] = useState('')
  const perKey = useMemo(
    () => new Map(colonne.map((c) => [c.key, c])),
    [colonne]
  )
  const nascoste = colonne.filter(
    (c) =>
      !visibili.includes(c.key) &&
      c.label.toLowerCase().includes(cerca.toLowerCase())
  )
  const sposta = (i: number, d: number) => {
    const n = [...visibili]
    const [x] = n.splice(i, 1)
    n.splice(i + d, 0, x!)
    onChange(n)
  }
  return (
    <Popover>
      <PopoverTrigger asChild>
        <Button variant='outline' size='sm' className='h-8'>
          <Columns3 />
          {t('columns.title')}
        </Button>
      </PopoverTrigger>
      <PopoverContent className='w-80 p-0' align='end'>
        <div className='flex items-center justify-between border-b p-2 ps-3'>
          <p className='text-sm font-medium'>
            {t('columns.visible', { count: visibili.length })}
          </p>
          <Button
            variant='ghost'
            size='sm'
            onClick={() =>
              onChange(
                colonne.filter((c) => c.defaultVisibile).map((c) => c.key)
              )
            }
          >
            <RotateCcw />
            {t('columns.defaults')}
          </Button>
        </div>
        <ScrollArea className='h-80'>
          <ul
            className='grid gap-0.5 p-2'
            aria-label={t('columns.visibleAria')}
          >
            {visibili.map((k, i) => (
              <li
                key={k}
                className='flex items-center gap-2 rounded px-1 text-sm hover:bg-muted'
              >
                <Checkbox
                  id={`col-${k}`}
                  checked
                  onCheckedChange={() =>
                    onChange(visibili.filter((x) => x !== k))
                  }
                />
                <label htmlFor={`col-${k}`} className='flex-1 truncate py-1'>
                  {perKey.get(k)?.label ?? k}
                </label>
                <Button
                  variant='ghost'
                  size='icon'
                  className='size-6'
                  disabled={i === 0}
                  onClick={() => sposta(i, -1)}
                  aria-label={`${t('columns.moveUp')} ${perKey.get(k)?.label}`}
                >
                  <ArrowUp className='size-3.5' />
                </Button>
                <Button
                  variant='ghost'
                  size='icon'
                  className='size-6'
                  disabled={i === visibili.length - 1}
                  onClick={() => sposta(i, 1)}
                  aria-label={`${t('columns.moveDown')} ${perKey.get(k)?.label}`}
                >
                  <ArrowDown className='size-3.5' />
                </Button>
              </li>
            ))}
          </ul>
          <div className='border-t p-2'>
            <Input
              placeholder={t('columns.search')}
              value={cerca}
              onChange={(e) => setCerca(e.target.value)}
              className='h-8'
              aria-label={t('columns.searchAria')}
            />
            <ul className='mt-2 grid gap-0.5'>
              {nascoste.map((c) => (
                <li
                  key={c.key}
                  className='flex items-center gap-2 rounded px-1 text-sm hover:bg-muted'
                >
                  <Checkbox
                    id={`col-${c.key}`}
                    checked={false}
                    onCheckedChange={() => onChange([...visibili, c.key])}
                  />
                  <label
                    htmlFor={`col-${c.key}`}
                    className='flex-1 truncate py-1'
                  >
                    {c.label}{' '}
                    <span className='text-xs text-muted-foreground'>
                      · {c.gruppo}
                    </span>
                  </label>
                </li>
              ))}
            </ul>
          </div>
        </ScrollArea>
      </PopoverContent>
    </Popover>
  )
}

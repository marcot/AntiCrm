import { Fragment, useMemo, useState } from 'react'
import { useI18n } from '@/i18n/provider'
import { Check, ChevronsUpDown, Filter, X } from 'lucide-react'
import { useUtenti } from '@/stores/auth-store'
import type { Colonna, Filtro } from '@/lib/api'
import { formatData, formatNumero } from '@/lib/format'
import { cn } from '@/lib/utils'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Command,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from '@/components/ui/command'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from '@/components/ui/popover'
import { ScrollArea } from '@/components/ui/scroll-area'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import {
  dateLiteralLabel,
  dateLiteralOptions,
  isDateLiteral,
  specificDateValue,
} from './date-literals'
import { defaultOp } from './filter-default'
import { operatoreKey, operatoreLabel, senzaValore } from './query-state'

type Props = {
  colonne: Colonna[]
  filters: Filtro[]
  onChange: (filters: Filtro[]) => void
  mostraLogica?: boolean
}

export function descriviFiltro(
  f: Filtro,
  col: Colonna | undefined,
  nomeUtente: (id: unknown) => string,
  translate?: (key: string) => string
) {
  const label = col?.label ?? f.field
  const op =
    translate?.(operatoreKey[f.op] ?? f.op) ?? operatoreLabel[f.op] ?? f.op
  if (senzaValore(f.op)) return `${label} ${op}`
  const fmt = (v: unknown) =>
    col?.tipo === 'Data' || col?.tipo === 'DataOra'
      ? isDateLiteral(v)
        ? translate
          ? dateLiteralLabel(v, translate)
          : v
        : formatData(String(v))
      : col?.tipo === 'Numero' ||
          col?.tipo === 'Valuta' ||
          col?.tipo === 'Percentuale'
        ? formatNumero(v)
        : col?.tipo === 'Utente'
          ? nomeUtente(v)
          : col?.tipo === 'Booleano'
            ? v === true || v === 'true'
              ? 'sì'
              : 'no'
            : String(v)
  const v = Array.isArray(f.value)
    ? f.op === 'between'
      ? f.value.map(fmt).join(' e ')
      : f.value.map(fmt).join(', ')
    : fmt(f.value)
  return `${label} ${op} ${v}`
}

/** Pulsante "Filtra" / "Aggiungi filtro" — usato nella barra degli strumenti. */
export function FiltriBarTrigger({
  colonne,
  filters,
  onChange,
}: {
  colonne: Colonna[]
  filters: Filtro[]
  onChange: (filters: Filtro[]) => void
}) {
  const { t } = useI18n()
  const [aperto, setAperto] = useState<number | 'nuovo' | null>(null)

  return (
    <Popover
      open={aperto === 'nuovo'}
      onOpenChange={(o) => setAperto(o ? 'nuovo' : null)}
    >
      <PopoverTrigger asChild>
        <Button
          variant='outline'
          size='sm'
          className='h-8 gap-1.5 border-dashed px-2.5'
        >
          <Filter className='size-3.5' />
          {filters.length === 0 ? t('filter.filter') : t('filter.add')}
          {filters.length > 0 && (
            <Badge variant='secondary' className='h-5 px-1 text-xs'>
              {filters.length}
            </Badge>
          )}
        </Button>
      </PopoverTrigger>
      <PopoverContent className='w-96' align='start'>
        <EditorFiltro
          colonne={colonne}
          onSave={(nf) => {
            onChange([...filters, nf])
            setAperto(null)
          }}
          onCancel={() => setAperto(null)}
        />
      </PopoverContent>
    </Popover>
  )
}

/** Elenco dei filtri attivi (chip). Il pulsante «Filtra» è ora in FiltriBarTrigger. */
export function FiltriBar({
  colonne,
  filters,
  onChange,
  mostraLogica = false,
}: Props) {
  const { t } = useI18n()
  const { nome } = useUtenti()
  const perKey = useMemo(
    () => new Map(colonne.map((c) => [c.key, c])),
    [colonne]
  )
  const [aperto, setAperto] = useState<number | 'nuovo' | null>(null)

  return (
    <div
      className='flex flex-wrap items-center gap-2'
      role='group'
      aria-label={t('filter.active')}
    >
      {filters.map((f, i) => (
        <Fragment key={`${f.field}-${i}`}>
          {mostraLogica && i > 0 && (
            <Select
              value={f.logic ?? 'and'}
              onValueChange={(logic: 'and' | 'or') =>
                onChange(
                  filters.map((item, j) =>
                    j === i ? { ...item, logic } : item
                  )
                )
              }
            >
              <SelectTrigger
                className='h-8 w-[4.5rem] px-2'
                aria-label={t('report.filterLogic')}
              >
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='and'>{t('report.logic.and')}</SelectItem>
                <SelectItem value='or'>{t('report.logic.or')}</SelectItem>
              </SelectContent>
            </Select>
          )}
          <Popover
            open={aperto === i}
            onOpenChange={(o) => setAperto(o ? i : null)}
          >
            <Badge
              variant='secondary'
              className='h-8 gap-1 ps-3 pe-1 text-sm font-normal'
            >
              <PopoverTrigger asChild>
                <button
                  type='button'
                  className='max-w-80 truncate hover:underline'
                  aria-label={`${t('filter.edit')}: ${descriviFiltro(f, perKey.get(f.field), nome, t)}`}
                >
                  {descriviFiltro(f, perKey.get(f.field), nome, t)}
                </button>
              </PopoverTrigger>
              <Button
                variant='ghost'
                size='icon'
                className='size-6'
                aria-label={`${t('filter.remove')}: ${descriviFiltro(f, perKey.get(f.field), nome, t)}`}
                onClick={() => onChange(filters.filter((_, j) => j !== i))}
              >
                <X className='size-3.5' />
              </Button>
            </Badge>
            <PopoverContent className='w-96' align='start'>
              <EditorFiltro
                colonne={colonne}
                iniziale={f}
                onSave={(nf) => {
                  onChange(
                    filters.map((x, j) =>
                      j === i ? { ...nf, logic: x.logic } : x
                    )
                  )
                  setAperto(null)
                }}
                onCancel={() => setAperto(null)}
              />
            </PopoverContent>
          </Popover>
        </Fragment>
      ))}
      {filters.length > 1 && (
        <Button
          variant='ghost'
          size='sm'
          className='h-8'
          onClick={() => onChange([])}
        >
          {t('filter.removeAll')}
        </Button>
      )}
    </div>
  )
}

function EditorFiltro({
  colonne,
  iniziale,
  onSave,
  onCancel,
}: {
  colonne: Colonna[]
  iniziale?: Filtro
  onSave: (f: Filtro) => void
  onCancel: () => void
}) {
  const { t } = useI18n()
  const [field, setField] = useState(iniziale?.field ?? '')
  const col = colonne.find((c) => c.key === field)
  const [op, setOp] = useState(iniziale?.op ?? (col ? defaultOp(col) : ''))
  const [value, setValue] = useState<unknown>(iniziale?.value ?? '')
  const [campoAperto, setCampoAperto] = useState(!iniziale)

  const gruppi = useMemo(() => {
    const m = new Map<string, Colonna[]>()
    for (const c of colonne) m.set(c.gruppo, [...(m.get(c.gruppo) ?? []), c])
    return [...m.entries()]
  }, [colonne])

  const valido =
    col &&
    op &&
    (senzaValore(op) ||
      (op === 'between'
        ? Array.isArray(value) &&
          value.length === 2 &&
          value.every((x) => x !== '')
        : Array.isArray(value)
          ? value.length > 0
          : value !== '' && value !== undefined))

  return (
    <form
      className='grid gap-3'
      onSubmit={(e) => {
        e.preventDefault()
        if (!valido || !col) return
        let v = value
        if (
          (col.tipo === 'Numero' ||
            col.tipo === 'Valuta' ||
            col.tipo === 'Percentuale') &&
          !Array.isArray(v)
        )
          v = Number(String(v).replace(/\./g, '').replace(',', '.'))
        if (
          (col.tipo === 'Numero' ||
            col.tipo === 'Valuta' ||
            col.tipo === 'Percentuale') &&
          Array.isArray(v)
        )
          v = v.map((x) =>
            Number(String(x).replace(/\./g, '').replace(',', '.'))
          )
        if (col.tipo === 'Booleano') v = v === true || v === 'true'
        onSave(senzaValore(op) ? { field, op } : { field, op, value: v })
      }}
    >
      <div className='grid gap-1.5'>
        <Label id='filtro-campo'>{t('filter.field')}</Label>
        <Popover open={campoAperto} onOpenChange={setCampoAperto}>
          <PopoverTrigger asChild>
            <Button
              variant='outline'
              role='combobox'
              aria-expanded={campoAperto}
              aria-labelledby='filtro-campo'
              className='justify-between font-normal'
            >
              {col?.label ?? t('filter.chooseField')}
              <ChevronsUpDown className='opacity-50' />
            </Button>
          </PopoverTrigger>
          <PopoverContent className='w-80 p-0' align='start'>
            <Command>
              <CommandInput placeholder={t('filter.searchField')} />
              <CommandList>
                <CommandEmpty>{t('filter.noFields')}</CommandEmpty>
                {gruppi.map(([g, cols]) => (
                  <CommandGroup key={g} heading={g}>
                    {cols.map((c) => (
                      <CommandItem
                        key={c.key}
                        value={`${c.label} ${c.key}`}
                        onSelect={() => {
                          setField(c.key)
                          setOp(defaultOp(c))
                          setValue(
                            c.tipo === 'Lista' || c.tipo === 'Utente' ? [] : ''
                          )
                          setCampoAperto(false)
                        }}
                      >
                        <Check
                          className={cn(
                            'size-4',
                            c.key === field ? 'opacity-100' : 'opacity-0'
                          )}
                        />
                        {c.label}
                      </CommandItem>
                    ))}
                  </CommandGroup>
                ))}
              </CommandList>
            </Command>
          </PopoverContent>
        </Popover>
      </div>
      {colonne.some((c) => c.key.startsWith('azienda.')) && (
        <p className='text-xs text-muted-foreground'>
          {t('filter.relatedCompanyFields')}
        </p>
      )}
      {col && (
        <div className='grid gap-1.5'>
          <Label htmlFor='filtro-op'>{t('filter.condition')}</Label>
          <Select
            value={op}
            onValueChange={(o) => {
              setOp(o)
              if (o === 'between') setValue(['', ''])
              else if (o === 'in' || o === 'notIn')
                setValue(Array.isArray(value) ? value : value ? [value] : [])
              else if (Array.isArray(value)) setValue(value[0] ?? '')
            }}
          >
            <SelectTrigger id='filtro-op' className='w-full'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {col.operatori.map((o) => (
                <SelectItem key={o} value={o}>
                  {t(operatoreKey[o] ?? o)}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      )}
      {col && op && !senzaValore(op) && (
        <ValoreFiltro col={col} op={op} value={value} onChange={setValue} />
      )}
      <div className='flex justify-end gap-2'>
        <Button type='button' variant='ghost' onClick={onCancel}>
          {t('common.cancel')}
        </Button>
        <Button type='submit' disabled={!valido}>
          {t('common.apply')}
        </Button>
      </div>
    </form>
  )
}

export function ValoreDataRelativa({
  id,
  value,
  onChange,
  showLabel = true,
}: {
  id: string
  value: string
  onChange: (value: string) => void
  showLabel?: boolean
}) {
  const { t } = useI18n()
  const specific = !isDateLiteral(value)
  return (
    <div className='grid gap-1.5'>
      {showLabel && <Label htmlFor={id}>{t('filter.value')}</Label>}
      <Select
        value={specific ? specificDateValue : value}
        onValueChange={(next) =>
          onChange(next === specificDateValue ? '' : next)
        }
      >
        <SelectTrigger id={`${id}-mode`} className='w-full'>
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          <SelectItem value={specificDateValue}>
            {t('filter.specificDate')}
          </SelectItem>
          {dateLiteralOptions.map((option) => (
            <SelectItem key={option.value} value={option.value}>
              {option.labelKey ? t(option.labelKey) : option.value}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
      {specific && (
        <Input
          id={id}
          type='date'
          value={value}
          onChange={(event) => onChange(event.target.value)}
          autoFocus
        />
      )}
    </div>
  )
}

function ValoreFiltro({
  col,
  op,
  value,
  onChange,
}: {
  col: Colonna
  op: string
  value: unknown
  onChange: (v: unknown) => void
}) {
  const { t } = useI18n()
  const { lista: utenti } = useUtenti()
  const tipoInput =
    col.tipo === 'Data' || col.tipo === 'DataOra' ? 'date' : 'text'
  const inputMode =
    col.tipo === 'Numero' || col.tipo === 'Valuta' || col.tipo === 'Percentuale'
      ? ('decimal' as const)
      : undefined

  if (op === 'between') {
    const v = Array.isArray(value) ? value : ['', '']
    return (
      <div className='grid grid-cols-2 gap-2'>
        <div className='grid gap-1.5'>
          <Label htmlFor='filtro-da'>{t('filter.from')}</Label>
          <Input
            id='filtro-da'
            type={tipoInput}
            inputMode={inputMode}
            value={String(v[0] ?? '')}
            onChange={(e) => onChange([e.target.value, v[1]])}
          />
        </div>
        <div className='grid gap-1.5'>
          <Label htmlFor='filtro-a'>{t('filter.to')}</Label>
          <Input
            id='filtro-a'
            type={tipoInput}
            inputMode={inputMode}
            value={String(v[1] ?? '')}
            onChange={(e) => onChange([v[0], e.target.value])}
          />
        </div>
      </div>
    )
  }

  if (col.tipo === 'Data' || col.tipo === 'DataOra')
    return (
      <ValoreDataRelativa
        id='filtro-valore'
        value={typeof value === 'string' ? value : ''}
        onChange={onChange}
      />
    )

  if (col.tipo === 'Booleano')
    return (
      <div className='grid gap-1.5'>
        <Label htmlFor='filtro-valore'>{t('filter.value')}</Label>
        <Select
          value={
            value === true || value === 'true'
              ? 'true'
              : value === false || value === 'false'
                ? 'false'
                : ''
          }
          onValueChange={(x) => onChange(x)}
        >
          <SelectTrigger id='filtro-valore' className='w-full'>
            <SelectValue placeholder={t('filter.choose')} />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value='true'>{t('filter.yes')}</SelectItem>
            <SelectItem value='false'>{t('filter.no')}</SelectItem>
          </SelectContent>
        </Select>
      </div>
    )

  const opzioni =
    col.tipo === 'Utente'
      ? utenti.map((u) => ({ value: u.id, label: u.nome }))
      : (col.opzioni ?? []).map((o) => ({ value: o, label: o }))
  if ((op === 'in' || op === 'notIn') && opzioni.length > 0) {
    const sel = Array.isArray(value) ? (value as string[]) : []
    return (
      <fieldset className='grid gap-1.5'>
        <legend className='mb-1.5 text-sm font-medium'>
          {t('filter.values')}
        </legend>
        <ScrollArea className='max-h-56'>
          <div className='grid gap-2 pe-3'>
            {opzioni.map((o) => (
              <label key={o.value} className='flex items-center gap-2 text-sm'>
                <Checkbox
                  checked={sel.includes(o.value)}
                  onCheckedChange={(c) =>
                    onChange(
                      c ? [...sel, o.value] : sel.filter((x) => x !== o.value)
                    )
                  }
                />
                {o.label}
              </label>
            ))}
          </div>
        </ScrollArea>
      </fieldset>
    )
  }
  if ((op === 'in' || op === 'notIn') && opzioni.length === 0) {
    const testo = Array.isArray(value)
      ? (value as string[]).join(', ')
      : String(value ?? '')
    return (
      <div className='grid gap-1.5'>
        <Label htmlFor='filtro-valore'>{t('filter.commaSeparated')}</Label>
        <Input
          id='filtro-valore'
          value={testo}
          onChange={(e) =>
            onChange(
              e.target.value
                .split(',')
                .map((x) => x.trim())
                .filter(Boolean)
            )
          }
        />
      </div>
    )
  }
  if ((op === 'eq' || op === 'neq') && opzioni.length > 0)
    return (
      <div className='grid gap-1.5'>
        <Label htmlFor='filtro-valore'>{t('filter.value')}</Label>
        <Select value={String(value ?? '')} onValueChange={onChange}>
          <SelectTrigger id='filtro-valore' className='w-full'>
            <SelectValue placeholder={t('filter.choose')} />
          </SelectTrigger>
          <SelectContent>
            {opzioni.map((o) => (
              <SelectItem key={o.value} value={o.value}>
                {o.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </div>
    )
  return (
    <div className='grid gap-1.5'>
      <Label htmlFor='filtro-valore'>{t('filter.value')}</Label>
      <Input
        id='filtro-valore'
        type={tipoInput}
        inputMode={inputMode}
        value={String(value ?? '')}
        onChange={(e) => onChange(e.target.value)}
        autoFocus
      />
    </div>
  )
}

import { runtimeLocale } from '@/i18n/runtime'

const dataOraOptions: Intl.DateTimeFormatOptions = {
  timeZone: 'Europe/Rome',
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
}
const soloDataOptions: Intl.DateTimeFormatOptions = {
  timeZone: 'Europe/Rome',
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
}

/** L'API restituisce date UTC: senza fuso esplicito le trattiamo comunque come UTC. */
function parse(value: string): Date {
  return new Date(/[zZ]|[+-]\d\d:\d\d$/.test(value) ? value : `${value}Z`)
}

/** «2026-03-05» è un giorno, non un istante: si formatta senza fuso orario. */
function soloGiorno(value: string, locale: string): string | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value)
  if (!m) return null
  return new Intl.DateTimeFormat(locale, {
    ...soloDataOptions,
    timeZone: 'UTC',
  }).format(new Date(Date.UTC(+m[1]!, +m[2]! - 1, +m[3]!)))
}

export function formatDataOra(value: unknown): string {
  if (typeof value !== 'string' || value === '') return ''
  const locale = runtimeLocale()
  const giorno = soloGiorno(value, locale)
  if (giorno) return giorno
  const d = parse(value)
  return Number.isNaN(d.getTime())
    ? value
    : new Intl.DateTimeFormat(locale, dataOraOptions).format(d)
}

export function formatData(value: unknown): string {
  if (typeof value !== 'string' || value === '') return ''
  const locale = runtimeLocale()
  const giorno = soloGiorno(value, locale)
  if (giorno) return giorno
  const d = parse(value)
  return Number.isNaN(d.getTime())
    ? value
    : new Intl.DateTimeFormat(locale, soloDataOptions).format(d)
}

export function formatNumero(value: unknown): string {
  if (value === null || value === undefined || value === '') return ''
  const n = typeof value === 'number' ? value : Number(value)
  return Number.isNaN(n)
    ? String(value)
    : new Intl.NumberFormat(runtimeLocale(), {
        maximumFractionDigits: 2,
      }).format(n)
}

export function nomeCompleto(
  nome: string | null | undefined,
  cognome: string | null | undefined
) {
  return [nome, cognome].filter(Boolean).join(' ')
}

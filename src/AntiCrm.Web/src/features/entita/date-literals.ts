export const specificDateValue = '__specific_date__'

export type DateLiteralOption = {
  value: string
  labelKey?: string
}

const fixedDateLiterals: DateLiteralOption[] = [
  { value: 'YESTERDAY', labelKey: 'filter.dateLiteral.yesterday' },
  { value: 'TODAY', labelKey: 'filter.dateLiteral.today' },
  { value: 'TOMORROW', labelKey: 'filter.dateLiteral.tomorrow' },
  { value: 'LAST_WEEK', labelKey: 'filter.dateLiteral.lastWeek' },
  { value: 'THIS_WEEK', labelKey: 'filter.dateLiteral.thisWeek' },
  { value: 'NEXT_WEEK', labelKey: 'filter.dateLiteral.nextWeek' },
  { value: 'LAST_MONTH', labelKey: 'filter.dateLiteral.lastMonth' },
  { value: 'THIS_MONTH', labelKey: 'filter.dateLiteral.thisMonth' },
  { value: 'NEXT_MONTH', labelKey: 'filter.dateLiteral.nextMonth' },
  { value: 'LAST_QUARTER', labelKey: 'filter.dateLiteral.lastQuarter' },
  { value: 'THIS_QUARTER', labelKey: 'filter.dateLiteral.thisQuarter' },
  { value: 'NEXT_QUARTER', labelKey: 'filter.dateLiteral.nextQuarter' },
  { value: 'LAST_YEAR', labelKey: 'filter.dateLiteral.lastYear' },
  { value: 'THIS_YEAR', labelKey: 'filter.dateLiteral.thisYear' },
  { value: 'NEXT_YEAR', labelKey: 'filter.dateLiteral.nextYear' },
  { value: 'LAST_90_DAYS', labelKey: 'filter.dateLiteral.last90Days' },
  { value: 'NEXT_90_DAYS', labelKey: 'filter.dateLiteral.next90Days' },
]

const parametricDateLiterals = [
  ...[7, 30, 60, 90, 120].flatMap((n) => [
    `LAST_N_DAYS:${n}`,
    `NEXT_N_DAYS:${n}`,
    `N_DAYS_AGO:${n}`,
  ]),
  ...[1, 2, 4, 8, 12].flatMap((n) => [
    `LAST_N_WEEKS:${n}`,
    `NEXT_N_WEEKS:${n}`,
    `N_WEEKS_AGO:${n}`,
  ]),
  ...[1, 2, 3, 6, 12].flatMap((n) => [
    `LAST_N_MONTHS:${n}`,
    `NEXT_N_MONTHS:${n}`,
    `N_MONTHS_AGO:${n}`,
  ]),
  ...[1, 2, 4].flatMap((n) => [
    `LAST_N_QUARTERS:${n}`,
    `NEXT_N_QUARTERS:${n}`,
    `N_QUARTERS_AGO:${n}`,
  ]),
  ...[1, 2, 3, 5].flatMap((n) => [
    `LAST_N_YEARS:${n}`,
    `NEXT_N_YEARS:${n}`,
    `N_YEARS_AGO:${n}`,
  ]),
].map((value): DateLiteralOption => ({ value }))

export const dateLiteralOptions: DateLiteralOption[] = [
  ...fixedDateLiterals,
  ...parametricDateLiterals,
]

const dateLiteralPattern = /^(?:LAST_N|NEXT_N)_(?:DAYS|WEEKS|MONTHS|QUARTERS|YEARS):[1-9]\d*$/
const dateAgoLiteralPattern = /^N_(?:DAYS|WEEKS|MONTHS|QUARTERS|YEARS)_AGO:[1-9]\d*$/

export function isDateLiteral(value: unknown): value is string {
  if (typeof value !== 'string') return false
  return (
    fixedDateLiterals.some((option) => option.value === value) ||
    dateLiteralPattern.test(value) ||
    dateAgoLiteralPattern.test(value)
  )
}

export function dateLiteralLabel(
  value: string,
  translate: (key: string) => string
) {
  const option = fixedDateLiterals.find((candidate) => candidate.value === value)
  return option?.labelKey ? translate(option.labelKey) : value
}

import { baseCatalog } from './catalog'

let currentLocale = 'it'
let overrides: Record<string, string> = {}

export function setRuntimeCatalog(
  locale: string,
  translations: Record<string, string>
) {
  currentLocale = locale
  overrides = translations
}

export function runtimeT(
  key: string,
  variables?: Record<string, string | number>
) {
  const bundled = baseCatalog[key]
  const value =
    overrides[key] ??
    bundled?.[currentLocale.toLowerCase().startsWith('en') ? 'en' : 'it'] ??
    key
  if (!variables) return value
  return value.replace(/\{\{?(\w+)\}?\}/g, (match, name: string) =>
    variables[name] === undefined ? match : String(variables[name])
  )
}

export function runtimeLocale() {
  return currentLocale
}

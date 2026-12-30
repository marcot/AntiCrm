import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
} from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, type Me } from '@/lib/api'
import { baseCatalog, type Locale } from './catalog'
import { setRuntimeCatalog } from './runtime'

type LocalePreference = 'auto' | Locale

type CatalogResponse = {
  locale: string
  lingue: string[]
  traduzioni: Record<string, string>
}

type I18nContextValue = {
  locale: Locale
  preference: LocalePreference
  availableLocales: string[]
  loading: boolean
  t: (key: string, variables?: Record<string, string | number>) => string
  setPreference: (preference: LocalePreference) => Promise<void>
  formatDate: (
    value: Date | string | number,
    options?: Intl.DateTimeFormatOptions
  ) => string
  formatNumber: (value: number, options?: Intl.NumberFormatOptions) => string
}

const I18nContext = createContext<I18nContextValue | null>(null)
const guestStorageKey = 'anticrm-locale:guest'

function readStorage(key: string): string | null {
  try {
    return window.localStorage.getItem(key)
  } catch {
    return null
  }
}

function writeStorage(key: string, value: string) {
  try {
    window.localStorage.setItem(key, value)
  } catch {
    // Storage disabilitato: la preferenza resta valida per la sessione.
  }
}

function browserLocale(): string {
  const language =
    typeof navigator === 'undefined' ? 'it' : navigator.language.toLowerCase()
  return language.startsWith('en') ? 'en' : 'it'
}

function storageKey(userId: string | undefined) {
  return userId ? `anticrm-locale:${userId}` : guestStorageKey
}

export function I18nProvider({ children }: { children: React.ReactNode }) {
  const queryClient = useQueryClient()
  const { data: me } = useQuery({
    queryKey: ['me'],
    queryFn: async (): Promise<Me | null> => {
      try {
        return (await api.get<Me>('/auth/me')).data
      } catch {
        return null
      }
    },
    staleTime: 60_000,
  })
  const userId = me?.id
  const [preference, setPreferenceState] = useState<LocalePreference>('auto')
  const [preferenceReady, setPreferenceReady] = useState(false)
  const preferenceUser = useRef<string | undefined>(undefined)

  useEffect(() => {
    if (preferenceUser.current === userId && preferenceReady) return
    preferenceUser.current = userId
    const stored = readStorage(storageKey(userId))
    const next = stored && stored !== 'auto' ? stored : (me?.lingua ?? 'auto')
    setPreferenceState(next)
    setPreferenceReady(true)
  }, [me?.lingua, preferenceReady, userId])

  const locale = preference === 'auto' ? browserLocale() : preference
  const catalogQuery = useQuery({
    queryKey: ['i18n', locale],
    queryFn: async () =>
      (
        await api.get<CatalogResponse>(
          `/i18n?locale=${encodeURIComponent(locale)}`
        )
      ).data,
    staleTime: 5 * 60_000,
    retry: 1,
  })

  const translations = catalogQuery.data?.traduzioni

  useEffect(() => {
    document.documentElement.lang = locale
    setRuntimeCatalog(locale, translations ?? {})
  }, [locale, translations])

  const setPreference = useCallback(
    async (next: LocalePreference) => {
      setPreferenceState(next)
      writeStorage(storageKey(userId), next)
      if (userId) {
        try {
          await api.put('/auth/preferences', {
            lingua: next === 'auto' ? null : next,
          })
          await queryClient.invalidateQueries({ queryKey: ['me'] })
        } catch {
          // La scelta locale non deve bloccarsi se la sessione è appena scaduta.
        }
      }
    },
    [queryClient, userId]
  )

  const t = useCallback(
    (key: string, variables?: Record<string, string | number>) => {
      const bundled = baseCatalog[key]
      const value =
        translations?.[key] ??
        bundled?.[locale.toLowerCase().startsWith('en') ? 'en' : 'it'] ??
        key
      if (!variables) return value
      return value.replace(/\{\{?(\w+)\}?\}/g, (match, name: string) =>
        variables[name] === undefined ? match : String(variables[name])
      )
    },
    [locale, translations]
  )

  const value = useMemo<I18nContextValue>(
    () => ({
      locale,
      preference: preferenceReady ? preference : 'auto',
      availableLocales: catalogQuery.data?.lingue ?? ['it', 'en'],
      loading: catalogQuery.isLoading,
      t,
      setPreference,
      formatDate: (input, options) =>
        new Intl.DateTimeFormat(locale, options).format(new Date(input)),
      formatNumber: (input, options) =>
        new Intl.NumberFormat(locale, options).format(input),
    }),
    [
      catalogQuery.data?.lingue,
      catalogQuery.isLoading,
      locale,
      preference,
      preferenceReady,
      setPreference,
      t,
    ]
  )

  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>
}

export function useI18n() {
  const value = useContext(I18nContext)
  if (!value) throw new Error('useI18n must be used inside I18nProvider')
  return value
}

export function useTranslation() {
  return useI18n().t
}

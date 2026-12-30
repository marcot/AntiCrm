import { createContext, useContext, useEffect, useState } from 'react'
import { getCookie, removeCookie, setCookie } from '@/lib/cookies'

export const accessibilityFontSizes = ['default', 'large', 'larger'] as const
export const accessibilityContrasts = ['default', 'high'] as const
export const accessibilityMotion = ['system', 'reduce', 'normal'] as const
export const accessibilityFocus = ['default', 'strong'] as const

export type AccessibilityFontSize = (typeof accessibilityFontSizes)[number]
export type AccessibilityContrast = (typeof accessibilityContrasts)[number]
export type AccessibilityMotion = (typeof accessibilityMotion)[number]
export type AccessibilityFocus = (typeof accessibilityFocus)[number]

type AccessibilityContextValue = {
  fontSize: AccessibilityFontSize
  contrast: AccessibilityContrast
  motion: AccessibilityMotion
  focus: AccessibilityFocus
  setFontSize: (fontSize: AccessibilityFontSize) => void
  setContrast: (contrast: AccessibilityContrast) => void
  setMotion: (motion: AccessibilityMotion) => void
  setFocus: (focus: AccessibilityFocus) => void
  resetAccessibility: () => void
}

const DEFAULT_FONT_SIZE: AccessibilityFontSize = 'default'
const DEFAULT_CONTRAST: AccessibilityContrast = 'default'
const DEFAULT_MOTION: AccessibilityMotion = 'system'
const DEFAULT_FOCUS: AccessibilityFocus = 'default'
const COOKIE_MAX_AGE = 60 * 60 * 24 * 365
const COOKIE_NAMES = {
  fontSize: 'accessibility-font-size',
  contrast: 'accessibility-contrast',
  motion: 'accessibility-motion',
  focus: 'accessibility-focus',
} as const

const AccessibilityContext = createContext<AccessibilityContextValue | null>(
  null
)

function readPreference<T extends string>(
  name: string,
  values: readonly T[],
  fallback: T
): T {
  const saved = getCookie(name)
  return values.includes(saved as T) ? (saved as T) : fallback
}

export function AccessibilityProvider({
  children,
}: {
  children: React.ReactNode
}) {
  const [fontSize, _setFontSize] = useState<AccessibilityFontSize>(() =>
    readPreference(
      COOKIE_NAMES.fontSize,
      accessibilityFontSizes,
      DEFAULT_FONT_SIZE
    )
  )
  const [contrast, _setContrast] = useState<AccessibilityContrast>(() =>
    readPreference(
      COOKIE_NAMES.contrast,
      accessibilityContrasts,
      DEFAULT_CONTRAST
    )
  )
  const [motion, _setMotion] = useState<AccessibilityMotion>(() =>
    readPreference(COOKIE_NAMES.motion, accessibilityMotion, DEFAULT_MOTION)
  )
  const [focus, _setFocus] = useState<AccessibilityFocus>(() =>
    readPreference(COOKIE_NAMES.focus, accessibilityFocus, DEFAULT_FOCUS)
  )
  const [systemReducedMotion, setSystemReducedMotion] = useState(
    () =>
      typeof window !== 'undefined' &&
      window.matchMedia('(prefers-reduced-motion: reduce)').matches
  )

  useEffect(() => {
    const mediaQuery = window.matchMedia('(prefers-reduced-motion: reduce)')
    const handleChange = () => setSystemReducedMotion(mediaQuery.matches)

    handleChange()
    mediaQuery.addEventListener('change', handleChange)
    return () => mediaQuery.removeEventListener('change', handleChange)
  }, [])

  useEffect(() => {
    const root = document.documentElement
    const shouldReduceMotion =
      motion === 'reduce' || (motion === 'system' && systemReducedMotion)

    root.dataset.fontSize = fontSize
    root.dataset.contrast = contrast
    root.dataset.motion = shouldReduceMotion ? 'reduce' : 'default'
    root.dataset.focus = focus
  }, [contrast, focus, fontSize, motion, systemReducedMotion])

  const setFontSize = (value: AccessibilityFontSize) => {
    setCookie(COOKIE_NAMES.fontSize, value, COOKIE_MAX_AGE)
    _setFontSize(value)
  }

  const setContrast = (value: AccessibilityContrast) => {
    setCookie(COOKIE_NAMES.contrast, value, COOKIE_MAX_AGE)
    _setContrast(value)
  }

  const setMotion = (value: AccessibilityMotion) => {
    setCookie(COOKIE_NAMES.motion, value, COOKIE_MAX_AGE)
    _setMotion(value)
  }

  const setFocus = (value: AccessibilityFocus) => {
    setCookie(COOKIE_NAMES.focus, value, COOKIE_MAX_AGE)
    _setFocus(value)
  }

  const resetAccessibility = () => {
    Object.values(COOKIE_NAMES).forEach(removeCookie)
    _setFontSize(DEFAULT_FONT_SIZE)
    _setContrast(DEFAULT_CONTRAST)
    _setMotion(DEFAULT_MOTION)
    _setFocus(DEFAULT_FOCUS)
  }

  return (
    <AccessibilityContext
      value={{
        fontSize,
        contrast,
        motion,
        focus,
        setFontSize,
        setContrast,
        setMotion,
        setFocus,
        resetAccessibility,
      }}
    >
      {children}
    </AccessibilityContext>
  )
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAccessibility() {
  const context = useContext(AccessibilityContext)
  if (!context) {
    throw new Error(
      'useAccessibility must be used within an AccessibilityProvider'
    )
  }
  return context
}

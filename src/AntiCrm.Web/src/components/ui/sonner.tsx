import { useEffect } from 'react'
import { Toaster as Sonner, ToasterProps } from 'sonner'
import { useTheme } from '@/context/theme-provider'

export function Toaster({ ...props }: ToasterProps) {
  const { theme = 'system' } = useTheme()

  // Un clic sulla notifica la chiude. Sonner la chiude da sé solo con il pulsante di chiusura (qui nascosto):
  // il clic sul corpo lo inoltra a quel pulsante. Link e pulsanti dentro la notifica (azioni) restano al loro compito.
  useEffect(() => {
    const alClic = (e: MouseEvent) => {
      const bersaglio = e.target as Element | null
      if (!bersaglio || bersaglio.closest('a, button')) return
      bersaglio
        .closest('[data-sonner-toast]')
        ?.querySelector<HTMLButtonElement>('[data-close-button]')
        ?.click()
    }
    document.addEventListener('click', alClic)
    return () => document.removeEventListener('click', alClic)
  }, [])

  return (
    <Sonner
      theme={theme as ToasterProps['theme']}
      position='top-center'
      expand
      className='toaster group [&_div[data-content]]:w-full max-w-[420px] cursor-pointer [&_[data-close-button]]:hidden'
      duration={5000}
      closeButton
      style={
        {
          '--normal-bg': 'var(--popover)',
          '--normal-text': 'var(--popover-foreground)',
          '--normal-border': 'var(--border)',
          '--accent-color': 'var(--primary)',
          '--accent-width': '2px',
        } as React.CSSProperties
      }
      {...props}
    />
  )
}

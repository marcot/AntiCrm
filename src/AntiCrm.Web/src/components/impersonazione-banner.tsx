import { useEffect, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { useI18n } from '@/i18n/provider'
import { useImpersonazione, useMe } from '@/stores/auth-store'
import { errorMessage } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { Button } from '@/components/ui/button'

/**
 * Banner persistente durante un'impersonazione: dice chi si sta vedendo e permette di tornare all'Admin.
 * Lo stato arriva da /auth/me, quindi sopravvive al refresh e resta coerente con il server.
 */
export function BannerImpersonazione() {
  const me = useMe()
  const { t } = useI18n()
  const qc = useQueryClient()
  const { termina } = useImpersonazione()
  const [inCorso, setInCorso] = useState(false)
  const imp = me?.impersonazione
  const scadeAlle = imp?.scadeAlle
  const bannerRef = useRef<HTMLDivElement>(null)
  const attivo = Boolean(imp)

  // La sidebar è fissa in alto: il suo bordo superiore segue l'altezza reale del banner.
  useEffect(() => {
    const radice = document.documentElement
    const banner = bannerRef.current
    if (!attivo || !banner) {
      radice.style.removeProperty('--banner-impersonazione')
      return
    }
    const misura = () => radice.style.setProperty('--banner-impersonazione', `${banner.offsetHeight}px`)
    misura()
    const osservatore = new ResizeObserver(misura)
    osservatore.observe(banner)
    return () => {
      osservatore.disconnect()
      radice.style.removeProperty('--banner-impersonazione')
    }
  }, [attivo])

  // Alla scadenza il server ripristina la sessione dell'Admin: si rilegge /auth/me per aggiornare il banner.
  useEffect(() => {
    if (!scadeAlle) return
    const attesa = new Date(scadeAlle).getTime() - Date.now() + 1000
    const timer = window.setTimeout(
      () => qc.invalidateQueries({ queryKey: ['me'] }),
      Math.max(attesa, 0)
    )
    return () => window.clearTimeout(timer)
  }, [scadeAlle, qc])

  if (!me || !imp || !scadeAlle) return null

  const ritorno = async () => {
    setInCorso(true)
    try {
      await termina()
    } catch (e) {
      toast.error(errorMessage(e))
    } finally {
      setInCorso(false)
    }
  }

  return (
    <div
      ref={bannerRef}
      role='status'
      className='sticky top-0 z-50 flex flex-wrap items-center justify-between gap-3 border-b border-amber-500/40 bg-amber-100 px-4 py-2 text-sm text-amber-950 dark:bg-amber-950 dark:text-amber-50'
    >
      <p className='min-w-0'>
        {t('impersonation.bannerText', {
          nome: me.nome,
          email: me.email,
          ora: formatDataOra(scadeAlle),
        })}
      </p>
      <Button size='sm' variant='outline' onClick={ritorno} disabled={inCorso}>
        {t('impersonation.return', { nome: imp.utenteOriginale.nome })}
      </Button>
    </div>
  )
}

import { Link, useRouterState } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { ArrowLeft, Wrench } from 'lucide-react'
import { Button } from '@/components/ui/button'

/** Scorciatoia per l'area di setup: amministrazione e impostazioni. */
export function SetupSwitch() {
  const pathname = useRouterState({ select: (s) => s.location.pathname })
  const nelSetup = pathname === '/setup' || pathname.startsWith('/setup/')
  const { t } = useI18n()
  return (
    <Button
      variant='ghost'
      size='icon'
      className='rounded-full'
      aria-label={nelSetup ? t('layout.backToApp') : t('nav.setup')}
      asChild
    >
      <Link to={nelSetup ? '/' : '/setup'}>
        {nelSetup ? (
          <ArrowLeft className='size-[1.2rem]' aria-hidden />
        ) : (
          <Wrench className='size-[1.2rem]' aria-hidden />
        )}
      </Link>
    </Button>
  )
}

import { Outlet } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Separator } from '@/components/ui/separator'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/layout/page-header'

/**
 * Layout dell'area «Impostazioni utente»: intestazione fissa e contenuto occupato
 * dalla sezione attiva (raggiunta dal menu laterale dedicato).
 * È un'area autonoma, accessibile a ogni utente autenticato (non richiede admin).
 */
export function UserSettings() {
  const { t } = useI18n()
  return (
    <>
      <PageHeader />
      <Main fixed>
        <div className='space-y-0.5'>
          <h1 className='text-2xl font-bold tracking-tight'>
            {t('userSettings.title')}
          </h1>
          <p className='text-muted-foreground'>{t('userSettings.description')}</p>
        </div>
        <Separator className='my-4 lg:my-6' />
        <div className='flex min-h-0 w-full flex-1 flex-col overflow-hidden p-1'>
          <Outlet />
        </div>
      </Main>
    </>
  )
}

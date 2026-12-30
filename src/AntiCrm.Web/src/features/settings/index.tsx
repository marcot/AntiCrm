import { Outlet } from '@tanstack/react-router'
import { Separator } from '@/components/ui/separator'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/layout/page-header'

/**
 * Le pagine delle Impostazioni si raggiungono dal menu laterale principale (voci sempre visibili),
 * quindi qui non c'è un secondo menu: il contenuto occupa tutta la pagina.
 */
export function Settings() {
  return (
    <>
      <PageHeader />
      <Main fixed>
        <div className='space-y-0.5'>
          <h1 className='text-2xl font-bold tracking-tight'>Impostazioni</h1>
          <p className='text-muted-foreground'>Il tuo account, le connessioni esterne e le preferenze di visualizzazione.</p>
        </div>
        <Separator className='my-4 lg:my-6' />
        <div className='flex min-h-0 w-full flex-1 flex-col overflow-hidden p-1'>
          <Outlet />
        </div>
      </Main>
    </>
  )
}

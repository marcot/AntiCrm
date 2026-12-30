import { Outlet, useRouterState } from '@tanstack/react-router'
import { getCookie } from '@/lib/cookies'
import { cn } from '@/lib/utils'
import { LayoutProvider } from '@/context/layout-provider'
import { SearchProvider } from '@/context/search-provider'
import { SidebarInset, SidebarProvider } from '@/components/ui/sidebar'
import { AppSidebar } from '@/components/layout/app-sidebar'
import { SetupSidebar } from '@/components/layout/setup-sidebar'
import { UserSettingsSidebar } from '@/components/layout/user-settings-sidebar'
import { SkipToMain } from '@/components/skip-to-main'
import { AssistenteAi } from '@/features/assistente/assistente-ai'
import { BannerImpersonazione } from '@/components/impersonazione-banner'
import { useRegistraPagine } from '@/features/navigazione/store'

type AuthenticatedLayoutProps = {
  children?: React.ReactNode
}

export function AuthenticatedLayout({ children }: AuthenticatedLayoutProps) {
  useRegistraPagine()
  const defaultOpen = getCookie('sidebar_state') !== 'false'
  const pathname = useRouterState({ select: (s) => s.location.pathname })
  const nelSetup = pathname === '/setup' || pathname.startsWith('/setup/')
  const nelleImpostazioniUtente =
    pathname === '/impostazioni-utente' || pathname.startsWith('/impostazioni-utente/')
  return (
    <SearchProvider>
      <LayoutProvider>
        <BannerImpersonazione />
        <SidebarProvider
          defaultOpen={defaultOpen}
          data-area={nelSetup ? 'setup' : nelleImpostazioniUtente ? 'user-settings' : 'workspace'}
          className={cn(nelSetup && 'setup-area')}
        >
          <SkipToMain />
          {nelSetup ? (
            <SetupSidebar />
          ) : nelleImpostazioniUtente ? (
            <UserSettingsSidebar />
          ) : (
            <AppSidebar />
          )}
          <SidebarInset
            className={cn(
              // Set content container, so we can use container queries
              '@container/content',

              // If layout is fixed, set the height
              // to 100svh to prevent overflow
              'has-data-[layout=fixed]:h-svh',

              // If layout is fixed and sidebar is inset,
              // set the height to 100svh - spacing (total margins) to prevent overflow
              'peer-data-[variant=inset]:has-data-[layout=fixed]:h-[calc(100svh-(var(--spacing)*4))]',

              // L'area di setup ha uno sfondo distinto (token --setup) dal bianco delle pagine principali.
              nelSetup && 'bg-setup setup-surface'
            )}
          >
            {children ?? <Outlet />}
          </SidebarInset>
          {!nelSetup && <AssistenteAi />}
        </SidebarProvider>
      </LayoutProvider>
    </SearchProvider>
  )
}

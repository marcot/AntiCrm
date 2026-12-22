import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Logo } from '@/assets/logo'
import { useLayout } from '@/context/layout-provider'
import {
  Sidebar,
  SidebarContent,
  SidebarHeader,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarRail,
  useSidebar,
} from '@/components/ui/sidebar'
import { userSettingsData } from './data/sidebar-data'
import { NavGroup } from './nav-group'

/**
 * Barra laterale dell'area «Impostazioni utente»: le sezioni personali come voci di menu.
 * Accessibile a ogni utente autenticato (niente filtraggio per admin).
 */
export function UserSettingsSidebar() {
  const { collapsible, variant } = useLayout()
  const { setOpenMobile } = useSidebar()
  const { t } = useI18n()
  const gruppi = userSettingsData.navGroups
  return (
    <Sidebar
      collapsible={collapsible}
      variant={variant}
      aria-label={t('profile.userSettings')}
    >
      <SidebarHeader>
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton
              size='lg'
              className='h-14 hover:bg-transparent active:bg-transparent'
              asChild
            >
              <Link
                to='/'
                onClick={() => setOpenMobile(false)}
                className='flex items-center gap-2.5 text-start leading-tight'
              >
                <Logo
                  className='size-8 shrink-0 text-primary'
                  aria-hidden='true'
                />
                <span className='grid min-w-0'>
                  <span className='truncate text-base font-bold tracking-tight'>
                    {t('userSettings.title')}
                  </span>
                  <span className='truncate text-[11px] text-muted-foreground'>
                    {t('userSettings.menuSubtitle')}
                  </span>
                </span>
              </Link>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarHeader>
      <SidebarContent>
        {gruppi.length > 0 ? (
          gruppi.map((props) => <NavGroup key={props.title} {...props} />)
        ) : (
          <p className='px-6 py-4 text-sm text-muted-foreground'>
            {t('common.noPageFound')}
          </p>
        )}
      </SidebarContent>
      <SidebarRail />
    </Sidebar>
  )
}

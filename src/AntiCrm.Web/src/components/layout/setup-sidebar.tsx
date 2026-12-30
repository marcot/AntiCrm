import { useState } from 'react'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Search } from 'lucide-react'
import { Logo } from '@/assets/logo'
import { useMe } from '@/stores/auth-store'
import { useLayout } from '@/context/layout-provider'
import { Input } from '@/components/ui/input'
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
import { setupData } from './data/sidebar-data'
import { NavGroup } from './nav-group'

/** Barra laterale dell'area di setup: amministrazione (solo admin) e impostazioni. */
export function SetupSidebar() {
  const { collapsible, variant } = useLayout()
  const { setOpenMobile } = useSidebar()
  const me = useMe()
  const { t } = useI18n()
  const [ricerca, setRicerca] = useState('')
  const query = ricerca.trim().toLocaleLowerCase()
  const gruppi = setupData.navGroups
    .filter((g) => !g.soloAdmin || me?.isAdmin)
    .map((g) => ({
      ...g,
      items: g.items.filter(
        (i) =>
          (!('soloAdmin' in i) || !i.soloAdmin || me?.isAdmin) &&
          (!query ||
            (i.titleKey ? t(i.titleKey) : i.title)
              .toLocaleLowerCase()
              .includes(query))
      ),
    }))
    .filter((g) => g.items.length > 0)
  return (
    <Sidebar
      collapsible={collapsible}
      variant={variant}
      aria-label={t('nav.setup')}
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
                    {t('nav.setup')}
                  </span>
                  <span className='truncate text-[11px] text-muted-foreground'>
                    {t('setup.configurationSubtitle')}
                  </span>
                </span>
              </Link>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarHeader>
      <SidebarContent>
        <div className='px-3 pt-1 group-data-[collapsible=icon]:hidden'>
          <div className='relative'>
            <Search
              className='pointer-events-none absolute start-2.5 top-1/2 size-4 -translate-y-1/2 text-muted-foreground'
              aria-hidden
            />
            <Input
              type='search'
              aria-label={t('setup.searchAria')}
              placeholder={t('setup.searchPlaceholder')}
              value={ricerca}
              onChange={(e) => setRicerca(e.target.value)}
              className='h-8 bg-sidebar ps-8 text-sm text-sidebar-foreground placeholder:text-sidebar-foreground/70'
            />
          </div>
        </div>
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

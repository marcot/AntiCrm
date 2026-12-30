import { Fragment } from 'react'
import { useI18n } from '@/i18n/provider'
import { Layers3 } from 'lucide-react'
import { useMe } from '@/stores/auth-store'
import { useLayout } from '@/context/layout-provider'
import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarHeader,
  SidebarRail,
} from '@/components/ui/sidebar'
import { useOggetti } from '@/features/oggetti/api'
import { AppTitle } from './app-title'
import { sidebarData } from './data/sidebar-data'
import { NavGroup } from './nav-group'

export function AppSidebar() {
  const { collapsible, variant } = useLayout()
  const me = useMe()
  const { t } = useI18n()
  const { data: oggetti = [] } = useOggetti()
  return (
    <Sidebar
      collapsible={collapsible}
      variant={variant}
      aria-label={t('nav.mainAria')}
    >
      <SidebarHeader>
        <AppTitle />
      </SidebarHeader>
      <SidebarContent>
        {sidebarData.navGroups
          .filter((g) => !g.soloAdmin || me?.isAdmin)
          .map((props) => (
            <Fragment key={props.title}>
              <NavGroup
                {...props}
                items={props.items.filter(
                  (i) => !('soloAdmin' in i && i.soloAdmin) || me?.isAdmin
                )}
              />
              {props.titleKey === 'nav.general' && oggetti.length > 0 && (
                <NavGroup
                  title='Oggetti'
                  titleKey='nav.objects'
                  items={oggetti.map((o) => ({
                    title: o.plurale,
                    url: `/objects/${o.name}`,
                    icon: Layers3,
                  }))}
                />
              )}
            </Fragment>
          ))}
      </SidebarContent>
      <SidebarFooter>
        <Rilascio />
      </SidebarFooter>
      <SidebarRail />
    </Sidebar>
  )
}

/** Versione e data della build, in piccolo in fondo alla sidebar; nascosta quando la sidebar è ridotta a icone. */
function Rilascio() {
  const { t, formatDate } = useI18n()
  const { commit, data } = __APP_RELEASE__
  const quando = formatDate(data, { dateStyle: 'short' })
  return (
    <p
      className='truncate px-2 text-[11px] text-muted-foreground group-data-[collapsible=icon]:hidden'
      title={`${commit ? `${commit} · ` : ''}${formatDate(data, { dateStyle: 'medium', timeStyle: 'short' })}`}
    >
      {commit
        ? t('nav.release', { versione: commit, data: quando })
        : t('nav.releaseDate', { data: quando })}
    </p>
  )
}

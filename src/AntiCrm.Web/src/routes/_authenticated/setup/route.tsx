import { createFileRoute, Outlet, useRouterState } from '@tanstack/react-router'
import { setupData } from '@/components/layout/data/sidebar-data'
import { useI18n } from '@/i18n/provider'
import { useTitoloPagina } from '@/hooks/use-titolo-pagina'
import { appBasepath } from '@/lib/record-routes'

/** Titolo della voce di setup che corrisponde al percorso corrente, se esiste. */
function SetupLayout() {
  const { t } = useI18n()
  const pathname = useRouterState({ select: (s) => s.location.pathname })
  const percorso = pathname.startsWith(appBasepath) ? pathname.slice(appBasepath.length) : pathname
  const voci = setupData.navGroups.flatMap((g) => g.items.flatMap((i) => i.items ?? [i]))
  const voce = voci.find((i) => i.url === percorso)
  useTitoloPagina(voce ? (voce.titleKey ? t(voce.titleKey) : voce.title) : undefined)
  return <Outlet />
}

/** Area di setup: amministrazione (solo admin) e impostazioni personali. */
export const Route = createFileRoute('/_authenticated/setup')({
  component: SetupLayout,
})

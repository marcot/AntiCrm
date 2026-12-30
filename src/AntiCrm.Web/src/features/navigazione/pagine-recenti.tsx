import { useNavigate, useRouterState } from '@tanstack/react-router'
import { History } from 'lucide-react'
import { useI18n } from '@/i18n/provider'
import { useMe } from '@/stores/auth-store'
import { cn } from '@/lib/utils'
import {
  setupData,
  sidebarData,
  userSettingsData,
} from '@/components/layout/data/sidebar-data'
import { chiavePagina, usePagineSalvate, type PaginaVisitata } from './store'

/** Voci di navigazione note, per dare un nome alle pagine che non impostano un titolo. */
const vociNote = [sidebarData, setupData, userSettingsData]
  .flatMap((d) => d.navGroups.flatMap((g) => g.items.flatMap((i) => (i.items ? i.items : [i]))))
  .filter((i): i is typeof i & { url: string; titleKey?: string } => typeof i.url === 'string')

function etichetta(p: PaginaVisitata, t: (k: string) => string) {
  if (p.titolo) return p.titolo
  const voce = vociNote
    .filter((v) => p.pathname === v.url || (v.url !== '/' && p.pathname.startsWith(v.url + '/')))
    .sort((a, b) => b.url.length - a.url.length)[0]
  if (voce) return voce.titleKey ? t(voce.titleKey) : voce.title
  return p.pathname === '/' ? t('nav.home') : (p.pathname.split('/').filter(Boolean).pop() ?? p.pathname)
}

/** Le due pagine visitate subito prima di quella corrente, cliccabili dall'intestazione di ogni pagina. */
export function PagineRecenti({ className }: { className?: string }) {
  const { t } = useI18n()
  const me = useMe()
  const navigate = useNavigate()
  const corrente = useRouterState({ select: (s) => s.location.pathname + s.location.searchStr })
  const precedenti = usePagineSalvate(me?.id)
    .filter((p) => chiavePagina(p) !== corrente)
    .slice(0, 2)
  if (precedenti.length === 0) return null

  return (
    <nav aria-label={t('nav.recentPages')} className={cn('hidden min-w-0 items-center gap-1 lg:flex', className)}>
      <History className='size-4 shrink-0 text-muted-foreground' aria-hidden />
      {precedenti.map((p) => {
        const nome = etichetta(p, t)
        return (
          <button
            key={chiavePagina(p)}
            type='button'
            title={nome}
            onClick={() => void navigate({ to: p.pathname, search: p.search as never })}
            className='max-w-40 truncate rounded-md px-2 py-1 text-sm text-muted-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none'
          >
            {nome}
          </button>
        )
      })}
    </nav>
  )
}

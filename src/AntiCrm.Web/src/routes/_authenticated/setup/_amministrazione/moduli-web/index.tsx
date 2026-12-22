import { useMemo, useState } from 'react'
import { createFileRoute, Link } from '@tanstack/react-router'
import { Plus, Search } from 'lucide-react'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/layout/page-header'
import { api } from '@/lib/api'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { useQuery } from '@tanstack/react-query'
import type { ModuloWeb } from './types'
import { StatoBadge, versionsToGroups } from './shared'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/moduli-web/')({
  component: ModuliWebListPage,
})

function ModuliWebListPage() {
  const { data: versioni = [], isLoading, isError } = useQuery({
    queryKey: ['admin', 'moduli-web'],
    queryFn: async () => (await api.get<ModuloWeb[]>('/admin/moduli-web')).data,
  })

  const [search, setSearch] = useState('')

  const ordered = useMemo(() => versionsToGroups(versioni), [versioni])

  const visibleVersions = useMemo(() => {
    const query = search.trim().toLocaleLowerCase('it')
    if (!query) return ordered
    return ordered.filter((item) =>
      `${item.nome} ${item.slug}`.toLocaleLowerCase('it').includes(query)
    )
  }, [ordered, search])

  return (
    <>
      <PageHeader />
      <Main fixed fluid className='min-h-0 !p-0'>
        <div className='flex min-h-0 flex-1 flex-col bg-background'>
          <div className='border-b border-border px-6 py-5'>
            <div className='flex items-start justify-between gap-3'>
              <div>
                <h1 className='text-lg font-semibold tracking-tight'>
                  Moduli web
                </h1>
                <p className='mt-1 text-xs text-muted-foreground'>
                  {versioni.length}{' '}
                  {versioni.length === 1 ? 'versione' : 'versioni'}
                </p>
              </div>
            </div>
            <div className='relative mt-5'>
              <Search className='pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground' />
              <Input
                value={search}
                onChange={(event) => setSearch(event.target.value)}
                placeholder='Cerca modulo'
                className='h-11 pl-9'
                aria-label='Cerca modulo'
              />
            </div>
            <Button className='mt-3 h-11 w-full' asChild>
              <Link to='/setup/moduli-web/$id' params={{ id: 'nuovo' }}>
                <Plus className='mr-1.5 size-4' />
                Nuovo modulo
              </Link>
            </Button>
          </div>

          <div
            className='divide-y divide-border'
            aria-label='Versioni dei moduli'
          >
            {isLoading && (
              <p className='px-6 py-6 text-sm text-muted-foreground'>
                Caricamento moduli…
              </p>
            )}
            {isError && (
              <p className='px-6 py-6 text-sm text-destructive'>
                Impossibile caricare i moduli. Riprova.
              </p>
            )}
            {!isLoading && !isError && visibleVersions.length === 0 && (
              <div className='px-6 py-8 text-sm text-muted-foreground'>
                {versioni.length === 0
                  ? 'Crea il primo modulo per iniziare.'
                  : 'Nessun modulo corrisponde alla ricerca.'}
              </div>
            )}
            {visibleVersions.map((module) => (
              <Link
                key={module.id}
                to='/setup/moduli-web/$id'
                params={{ id: String(module.id) }}
                className={cn(
                  'relative grid w-full gap-1 px-6 py-4 text-left transition-colors hover:bg-muted/60 focus-visible:z-10 focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none focus-visible:ring-inset'
                )}
              >
                <span className='flex items-start justify-between gap-2'>
                  <span className='min-w-0 truncate text-sm font-semibold'>
                    {module.nome}
                  </span>
                  <StatoBadge stato={module.stato} />
                </span>
                <span className='truncate text-xs text-muted-foreground'>
                  {module.slug}
                </span>
                {module.avvisiConformita?.length ? (
                  <span className='text-xs font-medium text-amber-700 dark:text-amber-300'>
                    Consenso GDPR da verificare
                  </span>
                ) : null}
                <span className='text-xs text-muted-foreground'>
                  Versione {module.numeroVersione}
                </span>
              </Link>
            ))}
          </div>
        </div>
      </Main>
    </>
  )
}

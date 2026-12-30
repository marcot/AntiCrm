import React from 'react'
import { useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  ArrowRight,
  Ban,
  Boxes,
  Building2,
  Clock,
  Laptop,
  Moon,
  Search,
  Sun,
  User,
} from 'lucide-react'
import { useMe } from '@/stores/auth-store'
import { rotteRecord } from '@/lib/record-routes'
import { useSearch } from '@/context/search-provider'
import { useTheme } from '@/context/theme-provider'
import {
  CommandDialog,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
  CommandSeparator,
} from '@/components/ui/command'
import {
  useRisultatiRicerca,
  useStoricoRicerche,
} from '@/features/ricerca/dati'
import {
  setupData,
  sidebarData,
  userSettingsData,
} from './layout/data/sidebar-data'
import { ScrollArea } from './ui/scroll-area'

function useDebounced<T>(value: T, ms: number) {
  const [v, setV] = React.useState(value)
  React.useEffect(() => {
    const t = setTimeout(() => setV(value), ms)
    return () => clearTimeout(t)
  }, [value, ms])
  return v
}

/** Menu comandi (⌘K): navigazione e ricerca rapida di Aziende, Contatti e record degli oggetti custom (per titolo). */
export function CommandMenu() {
  const navigate = useNavigate()
  const { setTheme } = useTheme()
  const { open, setOpen } = useSearch()
  const me = useMe()
  const { t } = useI18n()
  const [testo, setTesto] = React.useState('')
  const q = useDebounced(testo.trim(), 250)
  const { voci, aggiungi } = useStoricoRicerche(me?.id)

  const { data } = useRisultatiRicerca(open ? q : '', 5)

  const run = React.useCallback(
    (command: () => unknown, ricerca?: string) => {
      if (ricerca) aggiungi(ricerca)
      setOpen(false)
      setTesto('')
      command()
    },
    [setOpen, aggiungi]
  )

  return (
    <CommandDialog
      modal
      open={open}
      onOpenChange={setOpen}
      title={t('common.search')}
      description={t('command.description')}
    >
      <CommandInput
        placeholder={t('command.placeholder')}
        value={testo}
        onValueChange={setTesto}
      />
      <CommandList>
        <ScrollArea type='hover' className='h-80 pe-1'>
          <CommandEmpty>{t('common.noResults')}.</CommandEmpty>
          {q.length >= 2 && (
            <CommandGroup>
              <CommandItem
                value={`ricerca-pagina-${q}`}
                onSelect={() =>
                  run(() => navigate({ to: '/search', search: { q } }), q)
                }
              >
                <Search />
                <span>{t('search.page.openAll', { q })}</span>
              </CommandItem>
            </CommandGroup>
          )}
          {q.length < 2 && voci.length > 0 && (
            <CommandGroup heading={t('search.page.recent')}>
              {voci.map((v) => (
                <CommandItem
                  key={`r${v.q}`}
                  value={`recente-${v.q}`}
                  onSelect={() =>
                    run(() => navigate({ to: '/search', search: { q: v.q } }))
                  }
                >
                  <Clock />
                  <span>{v.q}</span>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {data && data.aziende.righe.length > 0 && (
            <CommandGroup heading={t('nav.companies')}>
              {data.aziende.righe.map((r) => (
                <CommandItem
                  key={`a${r.id}`}
                  value={`azienda-${r.id}-${q}`}
                  onSelect={() =>
                    run(
                      () =>
                        navigate({
                          to: rotteRecord.Azienda,
                          params: { id: String(r.id) },
                        }),
                      q
                    )
                  }
                >
                  <Building2 />
                  <span>{String(r.ragioneSociale)}</span>
                  <span className='ms-auto text-xs text-muted-foreground'>
                    {String(r.citta ?? '')}
                  </span>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {data && data.contatti.righe.length > 0 && (
            <CommandGroup heading={t('nav.contacts')}>
              {data.contatti.righe.map((r) => (
                <CommandItem
                  key={`c${r.id}`}
                  value={`contatto-${r.id}-${q}`}
                  onSelect={() =>
                    run(
                      () =>
                        navigate({
                          to: rotteRecord.Contatto,
                          params: { id: String(r.id) },
                        }),
                      q
                    )
                  }
                >
                  <User />
                  <span>{String(r.nomeCompleto)}</span>
                  <span className='ms-auto text-xs text-muted-foreground'>
                    {String(r['azienda.ragioneSociale'] ?? '')}
                  </span>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {data && data.esclusioni.righe.length > 0 && (
            <CommandGroup heading={t('nav.suppressionList')}>
              {data.esclusioni.righe.map((r) => (
                <CommandItem
                  key={`e${r.id}`}
                  value={`esclusione-${r.id}-${q}`}
                  onSelect={() =>
                    run(() => navigate({ to: '/black-list' }), q)
                  }
                >
                  <Ban />
                  <span>{r.collegato ?? r.nome ?? r.valore ?? r.motivo}</span>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {data && data.emailEscluse.righe.length > 0 && (
            <CommandGroup heading={t('privacy.tab.emailExclusions')}>
              {data.emailEscluse.righe.map((r) => (
                <CommandItem
                  key={`m${r.id}`}
                  value={`email-esclusa-${r.id}-${q}`}
                  onSelect={() =>
                    run(() => navigate({ to: '/black-list' }), q)
                  }
                >
                  <Ban />
                  <span>{r.email}</span>
                  <span className='ms-auto text-xs text-muted-foreground'>
                    {[r.contattoNome, r.contattoCognome]
                      .filter(Boolean)
                      .join(' ')}
                  </span>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {data?.oggetti.map((g) => (
            <CommandGroup key={`o${g.tipo}`} heading={g.plurale}>
              {g.righe.map((r) => (
                <CommandItem
                  key={`o${r.id}`}
                  value={`oggetto-${r.id}-${q}`}
                  onSelect={() =>
                    run(
                      () =>
                        navigate({
                          to: rotteRecord.Oggetto,
                          params: { name: g.name, id: String(r.id) },
                        }),
                      q
                    )
                  }
                >
                  <Boxes />
                  <span>{r.titolo}</span>
                </CommandItem>
              ))}
            </CommandGroup>
          ))}
          {[
            ...sidebarData.navGroups,
            ...setupData.navGroups,
            ...userSettingsData.navGroups,
          ]
            .filter((g) => !g.soloAdmin || me?.isAdmin)
            .map((group) => (
              <CommandGroup
                key={group.title}
                heading={group.titleKey ? t(group.titleKey) : group.title}
              >
                {group.items
                  .filter(
                    (item) =>
                      !('soloAdmin' in item && item.soloAdmin) || me?.isAdmin
                  )
                  .flatMap((item) => (item.url ? [item] : (item.items ?? [])))
                  .map((item) => (
                    <CommandItem
                      key={String(item.url)}
                      value={item.titleKey ? t(item.titleKey) : item.title}
                      onSelect={() => run(() => navigate({ to: item.url }))}
                    >
                      <ArrowRight className='size-3 text-muted-foreground/80' />
                      {item.titleKey ? t(item.titleKey) : item.title}
                    </CommandItem>
                  ))}
              </CommandGroup>
            ))}
          <CommandSeparator />
          <CommandGroup heading={t('appearance.theme')}>
            <CommandItem onSelect={() => run(() => setTheme('light'))}>
              <Sun /> <span>{t('appearance.light')}</span>
            </CommandItem>
            <CommandItem onSelect={() => run(() => setTheme('dark'))}>
              <Moon className='scale-90' />
              <span>{t('appearance.dark')}</span>
            </CommandItem>
            <CommandItem onSelect={() => run(() => setTheme('system'))}>
              <Laptop />
              <span>{t('appearance.system')}</span>
            </CommandItem>
          </CommandGroup>
        </ScrollArea>
      </CommandList>
    </CommandDialog>
  )
}

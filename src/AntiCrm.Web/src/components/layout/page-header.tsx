import { Header } from '@/components/layout/header'
import { ProfileDropdown } from '@/components/profile-dropdown'
import { Search } from '@/components/search'
import { SetupSwitch } from '@/components/setup-switch'
import { ThemeSwitch } from '@/components/theme-switch'

/** Intestazione comune delle pagine autenticate. */
export function PageHeader() {
  return (
    <Header fixed>
      <Search className='me-auto' />
      <ThemeSwitch />
      <SetupSwitch />
      <ProfileDropdown />
    </Header>
  )
}

export function PageTitle({
  title,
  desc,
  children,
}: {
  title: string
  desc?: React.ReactNode
  children?: React.ReactNode
}) {
  return (
    <div className='mb-3 flex flex-wrap items-end justify-between gap-x-8 gap-y-4'>
      <div>
        <h1 className='text-[1.85rem] leading-[1.08] font-semibold tracking-[-0.035em] text-balance'>
          {title}
        </h1>
        {desc && (
          <p className='mt-1 max-w-3xl text-sm leading-6 text-muted-foreground'>
            {desc}
          </p>
        )}
      </div>
      {children && <div className='flex flex-wrap gap-2'>{children}</div>}
    </div>
  )
}

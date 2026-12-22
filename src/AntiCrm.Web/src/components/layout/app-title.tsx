import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Menu, X } from 'lucide-react'
import { Logo } from '@/assets/logo'
import { cn } from '@/lib/utils'
import {
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  useSidebar,
} from '@/components/ui/sidebar'
import { Button } from '../ui/button'

export function AppTitle() {
  const { setOpenMobile } = useSidebar()
  const { t } = useI18n()
  return (
    <SidebarMenu>
      <SidebarMenuItem>
        <SidebarMenuButton
          size='lg'
          className='h-14 gap-0 py-0 hover:bg-transparent active:bg-transparent'
          asChild
        >
          <div>
            <Logo
              className='me-2.5 size-8 shrink-0 text-primary'
              aria-hidden='true'
            />
            <Link
              to='/'
              onClick={() => setOpenMobile(false)}
              className='grid flex-1 text-start text-sm leading-tight'
            >
              <span className='truncate text-base font-bold tracking-tight'>
                anticrm
              </span>
              <span className='truncate text-[11px] text-muted-foreground'>
                {t('app.subtitle')}
              </span>
            </Link>
            <ToggleSidebar />
          </div>
        </SidebarMenuButton>
      </SidebarMenuItem>
    </SidebarMenu>
  )
}

function ToggleSidebar({
  className,
  onClick,
  ...props
}: React.ComponentProps<typeof Button>) {
  const { toggleSidebar } = useSidebar()
  const { t } = useI18n()

  return (
    <Button
      data-sidebar='trigger'
      data-slot='sidebar-trigger'
      variant='ghost'
      size='icon'
      className={cn('aspect-square size-8 max-md:scale-125', className)}
      onClick={(event) => {
        onClick?.(event)
        toggleSidebar()
      }}
      {...props}
    >
      <X className='md:hidden' />
      <span className='sr-only'>{t('layout.toggleSidebar')}</span>
      <Menu className='max-md:hidden' />
      <span className='sr-only'>{t('layout.toggleSidebar')}</span>
    </Button>
  )
}

import { useI18n } from '@/i18n/provider'
import {
  Building2,
  FileBarChart2,
  PanelLeft,
  Search,
  Users,
} from 'lucide-react'
import { Logo } from '@/assets/logo'

type AuthLayoutProps = {
  children: React.ReactNode
  showcase?: boolean
}

const previewCompanies = [
  {
    name: 'Officina Rossi',
    city: 'Milano',
    contacts: 4,
    email: 'info@officinarossi.example',
  },
  {
    name: 'Nord Meccanica',
    city: 'Torino',
    contacts: 2,
    email: 'contatti@nordmeccanica.example',
  },
  {
    name: 'Studio Verdi',
    city: 'Bologna',
    contacts: 3,
    email: 'info@studioverdi.example',
  },
  {
    name: 'Linea Servizi',
    city: 'Padova',
    contacts: 5,
    email: 'hello@lineaservizi.example',
  },
  {
    name: 'Alfa Logistica',
    city: 'Parma',
    contacts: 2,
    email: 'info@alfalogistica.example',
  },
  {
    name: 'Forma Digitale',
    city: 'Firenze',
    contacts: 4,
    email: 'team@formadigitale.example',
  },
]

export function AuthLayout({ children, showcase = false }: AuthLayoutProps) {
  const { t } = useI18n()

  if (showcase) {
    return (
      <main className='grid min-h-svh bg-background lg:grid-cols-2'>
        <section className='flex min-h-svh items-center justify-center px-6 py-12 sm:px-10 lg:px-12'>
          <div className='w-full max-w-96 lg:-translate-y-6'>
            <div className='mb-14 flex items-center justify-center gap-2.5'>
              <Logo className='size-9' />
              <span className='text-xl font-semibold tracking-tight'>
                anticrm
              </span>
            </div>
            {children}
          </div>
        </section>
        <aside
          aria-hidden='true'
          className='relative hidden min-h-svh overflow-hidden bg-sidebar lg:block'
        >
          <div className='absolute top-[18%] left-[20%] w-[55rem] overflow-hidden rounded-xl border border-border bg-background shadow-[0_18px_55px_-18px_rgb(24_49_60_/_0.28)]'>
            <div className='flex h-10 items-center gap-2 border-b border-border bg-card px-4'>
              <span className='size-2 rounded-full bg-[#e78a7e]' />
              <span className='size-2 rounded-full bg-[#e8bd65]' />
              <span className='size-2 rounded-full bg-[#78bd9b]' />
              <div className='mx-auto h-5 w-48 rounded bg-muted' />
            </div>
            <div className='flex h-[calc(100svh-10rem)] min-h-[33rem]'>
              <div className='w-44 shrink-0 border-r border-border bg-sidebar px-3 py-5'>
                <div className='mb-9 flex items-center gap-2 px-1'>
                  <Logo className='size-6' />
                  <span className='text-sm font-semibold'>anticrm</span>
                </div>
                <div className='space-y-1 text-xs text-muted-foreground'>
                  <div className='flex items-center gap-2 rounded-md px-2 py-2'>
                    <PanelLeft className='size-3.5' />
                    {t('nav.dashboard')}
                  </div>
                  <div className='flex items-center gap-2 rounded-md bg-accent px-2 py-2 font-medium text-accent-foreground'>
                    <Building2 className='size-3.5' />
                    {t('nav.companies')}
                  </div>
                  <div className='flex items-center gap-2 rounded-md px-2 py-2'>
                    <Users className='size-3.5' />
                    {t('nav.contacts')}
                  </div>
                  <div className='flex items-center gap-2 rounded-md px-2 py-2'>
                    <FileBarChart2 className='size-3.5' />
                    {t('nav.reports')}
                  </div>
                </div>
              </div>
              <div className='min-w-0 flex-1 bg-background'>
                <div className='flex h-14 items-center justify-between border-b border-border px-7'>
                  <PanelLeft className='size-4 text-muted-foreground' />
                  <div className='flex items-center gap-2 rounded-md border border-border px-3 py-1.5 text-xs text-muted-foreground'>
                    <Search className='size-3.5' />
                    {t('common.search')}
                  </div>
                </div>
                <div className='px-8 pt-9'>
                  <h2 className='text-2xl font-semibold tracking-tight'>
                    {t('nav.companies')}
                  </h2>
                  <p className='mt-2 text-sm text-muted-foreground'>
                    {t('auth.sampleData')}
                  </p>
                  <div className='mt-8 rounded-lg border border-border bg-card'>
                    <div className='flex h-12 items-center justify-between border-b border-border px-5'>
                      <span className='flex items-center gap-2 text-xs text-muted-foreground'>
                        <Search className='size-3.5' />
                        {t('list.search')}
                      </span>
                      <span className='rounded-md bg-primary px-2.5 py-1 text-xs font-medium text-primary-foreground'>
                        {t('companies.new')}
                      </span>
                    </div>
                    <div className='grid h-10 grid-cols-[13rem_7rem_1fr] items-center gap-8 border-b border-border bg-table-header px-5 text-xs font-medium text-muted-foreground'>
                      <span>{t('common.name')}</span>
                      <span>{t('common.contacts')}</span>
                      <span>{t('common.email')}</span>
                    </div>
                    {previewCompanies.map((company) => (
                      <div
                        key={company.name}
                        className='grid h-[4.25rem] grid-cols-[13rem_7rem_1fr] items-center gap-8 border-b border-border px-5 text-sm last:border-0'
                      >
                        <div className='flex items-center gap-3'>
                          <div className='flex size-8 shrink-0 items-center justify-center rounded-md bg-secondary text-primary'>
                            <Building2 className='size-4' />
                          </div>
                          <div>
                            <p className='font-medium'>{company.name}</p>
                            <p className='text-xs text-muted-foreground'>
                              {company.city}
                            </p>
                          </div>
                        </div>
                        <span>{company.contacts}</span>
                        <span className='text-muted-foreground'>
                          {company.email}
                        </span>
                      </div>
                    ))}
                  </div>
                </div>
              </div>
            </div>
          </div>
        </aside>
      </main>
    )
  }

  return (
    <main className='grid min-h-svh grid-cols-1 bg-background lg:grid-cols-[minmax(20rem,1fr)_minmax(26rem,1fr)]'>
      <div className='hidden flex-col justify-between bg-sidebar p-12 lg:flex'>
        <div className='flex items-center gap-3'>
          <Logo className='size-10 text-primary' />
          <span className='text-xl font-bold tracking-tight'>anticrm</span>
        </div>
        <div className='max-w-md'>
          <p className='text-[2.5rem] leading-tight font-semibold tracking-[-0.03em]'>
            {t('auth.heroTitle')}
          </p>
          <p className='mt-5 text-base text-muted-foreground'>
            {t('auth.heroDescription')}
          </p>
        </div>
        <p className='text-sm text-muted-foreground'>{t('auth.productName')}</p>
      </div>
      <div className='mx-auto flex w-full max-w-lg flex-col justify-center px-5 py-10 sm:px-10'>
        <div className='mb-8 flex items-center gap-3 lg:hidden'>
          <Logo className='size-9 text-primary' />
          <p className='text-xl font-bold tracking-tight'>anticrm</p>
        </div>
        {children}
      </div>
    </main>
  )
}

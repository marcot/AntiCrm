import { Link, useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { FileUp, Pencil } from 'lucide-react'
import { useMe } from '@/stores/auth-store'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { AvvisoLinkedIn } from '@/features/cruscotto'
import { AvvisoSharePoint } from '@/features/sharepoint/avviso'
import { useClonaDashboard, useHomeDashboard, useImpostaHome } from './api'
import { GrigliaDashboard } from './pagina'

/**
 * Home: la dashboard (o il solo componente) scelta dall'utente. Senza una scelta — o se la dashboard
 * non esiste più o non è più condivisa — è la Home originale, una dashboard di sistema in sola lettura:
 * per personalizzarla la si duplica, si modifica la copia e la si sceglie come home.
 */
export function HomePage() {
  const me = useMe()
  const { t } = useI18n()
  const { data, isLoading } = useHomeDashboard()
  const imposta = useImpostaHome()
  const clona = useClonaDashboard()
  const navigate = useNavigate()

  if (isLoading || !data)
    return (
      <>
        <PageHeader />
        <Main>
          <Skeleton className='h-60 w-full' aria-label={t('home.loading')} />
        </Main>
      </>
    )

  const { dashboard, dati, predefinita } = data
  const personalizza = () =>
    clona.mutate(dashboard.id, {
      onSuccess: (r) =>
        navigate({ to: '/dashboard/$id', params: { id: String(r.id) } }),
    })

  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-8 [&>*]:min-w-0'>
        {predefinita ? (
          <PageTitle
            title={t('home.greeting', { name: me?.nome.split(' ')[0] ?? '' })}
            desc={t('home.description')}
          >
            <Button
              variant='outline'
              disabled={clona.isPending}
              onClick={personalizza}
            >
              <Pencil />
              {t('home.customize')}
            </Button>
            <Button variant='outline' asChild>
              <Link to='/setup/import'>
                <FileUp />
                {t('home.importFile')}
              </Link>
            </Button>
          </PageTitle>
        ) : (
          <PageTitle
            title={dashboard.nome}
            desc={
              dashboard.componenteId
                ? t('home.dashboardComponent')
                : t('home.yourDashboard')
            }
          >
            <Button variant='outline' asChild>
              <Link to='/dashboard/$id' params={{ id: String(dashboard.id) }}>
                {t('home.openDashboard')}
              </Link>
            </Button>
            <Button
              variant='outline'
              disabled={imposta.isPending}
              onClick={() => imposta.mutate({ dashboardId: null })}
            >
              {t('home.restoreOriginal')}
            </Button>
          </PageTitle>
        )}
        <AvvisoLinkedIn />
        <AvvisoSharePoint />
        <GrigliaDashboard dati={dati} />
      </Main>
    </>
  )
}

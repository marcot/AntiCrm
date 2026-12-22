import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { ArrowLeft } from 'lucide-react'
import { Badge } from '@/components/ui/badge'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { useOggettiOm } from './api'
import { TabCampi } from './tab-campi'
import { TabRelazioni } from './tab-relazioni'
import { TabSicurezza } from './tab-sicurezza'
import { TabLayout } from './tab-layout'
import { TabImpostazioni } from './tab-impostazioni'
import { TabAzioni, TabRegole } from './tab-regole-azioni'

/** Scheda di un oggetto: i suoi campi (standard, custom, calcolati, relazioni) e le impostazioni. */
export function DettaglioOggettoPage({ name }: { name: string }) {
  const { t } = useI18n()
  const { data, isLoading } = useOggettiOm()
  const oggetto = data?.find((o) => o.name === name)

  return (
    <>
      <PageHeader />
      <Main className='grid gap-6 [&>*]:min-w-0'>
        <Link
          to='/setup/object-manager'
          className='inline-flex w-fit items-center gap-1 text-sm text-muted-foreground hover:underline'
        >
          <ArrowLeft className='size-4' />
          {t('objectManager.torna')}
        </Link>
        {isLoading && (
          <p className='text-sm text-muted-foreground'>
            {t('objectManager.caricamento')}
          </p>
        )}
        {!isLoading && !oggetto && (
          <p className='text-sm text-muted-foreground'>
            {t('objectManager.nonTrovato')}
          </p>
        )}
        {oggetto && (
          <>
            <PageTitle
              title={oggetto.plurale}
              desc={t('objectManager.dettaglioDesc')}
            >
              <Badge
                variant={oggetto.tipo === 'standard' ? 'outline' : oggetto.sistema ? 'secondary' : 'default'}
              >
                {oggetto.sistema
                  ? t('objectManager.tipoSistema')
                  : oggetto.tipo === 'standard'
                    ? t('objectManager.tipoStandard')
                    : t('objectManager.tipoCustom')}
              </Badge>
            </PageTitle>
            <Tabs defaultValue='campi'>
              <TabsList>
                <TabsTrigger value='campi'>
                  {t('objectManager.tabCampi')}
                </TabsTrigger>
                <TabsTrigger value='relazioni'>
                  {t('objectManager.tabRelazioni')}
                </TabsTrigger>
                <TabsTrigger value='regole'>
                  {t('objectManager.tabRegole')}
                </TabsTrigger>
                <TabsTrigger value='azioni'>
                  {t('objectManager.tabAzioni')}
                </TabsTrigger>
                <TabsTrigger value='sicurezza'>
                  {t('objectManager.tabSicurezza')}
                </TabsTrigger>
                <TabsTrigger value='layout'>
                  {t('objectManager.tabLayout')}
                </TabsTrigger>
                <TabsTrigger value='impostazioni'>
                  {t('objectManager.tabImpostazioni')}
                </TabsTrigger>
              </TabsList>
              <TabsContent value='campi' className='mt-4'>
                <TabCampi oggetto={oggetto} />
              </TabsContent>
              <TabsContent value='relazioni' className='mt-4'>
                <TabRelazioni oggetto={oggetto} />
              </TabsContent>
              <TabsContent value='regole' className='mt-4'>
                <TabRegole oggetto={oggetto} />
              </TabsContent>
              <TabsContent value='azioni' className='mt-4'>
                <TabAzioni oggetto={oggetto} />
              </TabsContent>
              <TabsContent value='sicurezza' className='mt-4'>
                <TabSicurezza oggetto={oggetto} />
              </TabsContent>
              <TabsContent value='layout' className='mt-4'>
                <TabLayout oggetto={oggetto} />
              </TabsContent>
              <TabsContent value='impostazioni' className='mt-4'>
                <TabImpostazioni oggetto={oggetto} />
              </TabsContent>
            </Tabs>
          </>
        )}
      </Main>
    </>
  )
}

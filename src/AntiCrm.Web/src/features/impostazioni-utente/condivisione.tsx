import { useI18n } from '@/i18n/provider'
import { ContentSection } from '@/features/settings/components/content-section'
import { CondividiSempreForm } from '@/features/condivisione/condividi-sempre'

/** Sezione «Condivisione»: con chi nascono condivisi i record che crei. */
export function CondivisioneSection() {
  const { t } = useI18n()
  return (
    <ContentSection title={t('nav.sharing')} desc={t('sharing.pageDescription')}>
      <CondividiSempreForm />
    </ContentSection>
  )
}

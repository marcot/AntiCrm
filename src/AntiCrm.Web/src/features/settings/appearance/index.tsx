import { useI18n } from '@/i18n/provider'
import { ContentSection } from '../components/content-section'
import { AppearanceForm } from './appearance-form'

export function SettingsAppearance() {
  const { t } = useI18n()
  return (
    <ContentSection
      title={t('nav.appearance')}
      desc={t('appearance.description')}
    >
      <AppearanceForm />
    </ContentSection>
  )
}

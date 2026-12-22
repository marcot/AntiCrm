import { useI18n } from '@/i18n/provider'
import { ContentSection } from '@/features/settings/components/content-section'
import { SessioneLinkedIn } from '@/features/settings/linkedin/sessione-linkedin'

/** Sezione «Sessione LinkedIn». */
export function LinkedInSection() {
  const { t } = useI18n()
  return (
    <ContentSection
      title={t('userSettings.linkedinTitle')}
      desc={t('userSettings.linkedinDescription')}
    >
      <SessioneLinkedIn />
    </ContentSection>
  )
}

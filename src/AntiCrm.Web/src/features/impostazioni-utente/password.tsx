import { useI18n } from '@/i18n/provider'
import { ContentSection } from '@/features/settings/components/content-section'
import { AccountForm } from '@/features/settings/account/account-form'

/** Sezione «Cambia password». */
export function PasswordSection() {
  const { t } = useI18n()
  return (
    <ContentSection
      title={t('userSettings.passwordTitle')}
      desc={t('userSettings.passwordDescription')}
    >
      <AccountForm />
    </ContentSection>
  )
}

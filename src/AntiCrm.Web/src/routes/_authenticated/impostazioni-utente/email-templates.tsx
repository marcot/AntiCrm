import { createFileRoute } from '@tanstack/react-router'
import { EmailTemplatesPage } from '@/features/email-templates'

export const Route = createFileRoute(
  '/_authenticated/impostazioni-utente/email-templates'
)({
  component: EmailTemplatesPage,
})

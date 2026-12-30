import { createFileRoute } from '@tanstack/react-router'
import { LinkedInSection } from '@/features/impostazioni-utente/linkedin'

export const Route = createFileRoute('/_authenticated/impostazioni-utente/linkedin')({
  component: LinkedInSection,
})

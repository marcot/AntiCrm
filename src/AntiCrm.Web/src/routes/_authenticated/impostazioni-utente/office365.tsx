import { createFileRoute } from '@tanstack/react-router'
import { Office365Section } from '@/features/impostazioni-utente/office365'

export const Route = createFileRoute('/_authenticated/impostazioni-utente/office365')({
  component: Office365Section,
})

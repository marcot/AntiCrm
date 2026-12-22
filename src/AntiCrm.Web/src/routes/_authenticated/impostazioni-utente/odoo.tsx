import { createFileRoute } from '@tanstack/react-router'
import { OdooSection } from '@/features/impostazioni-utente/odoo'

export const Route = createFileRoute(
  '/_authenticated/impostazioni-utente/odoo'
)({
  component: OdooSection,
})

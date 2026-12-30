import { createFileRoute } from '@tanstack/react-router'
import { CondivisioneSection } from '@/features/impostazioni-utente/condivisione'

export const Route = createFileRoute(
  '/_authenticated/impostazioni-utente/condivisione'
)({
  component: CondivisioneSection,
})

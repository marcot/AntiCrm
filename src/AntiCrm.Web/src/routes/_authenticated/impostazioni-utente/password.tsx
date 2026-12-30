import { createFileRoute } from '@tanstack/react-router'
import { PasswordSection } from '@/features/impostazioni-utente/password'

export const Route = createFileRoute('/_authenticated/impostazioni-utente/password')({
  component: PasswordSection,
})

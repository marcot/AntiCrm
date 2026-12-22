import { createFileRoute } from '@tanstack/react-router'
import { UserSettings } from '@/features/impostazioni-utente'

export const Route = createFileRoute('/_authenticated/impostazioni-utente')({
  component: UserSettings,
})

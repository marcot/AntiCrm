import { createFileRoute } from '@tanstack/react-router'
import { SettingsAppearance } from '@/features/settings/appearance'

/** Sezione «Aspetto» nell'area delle impostazioni utente. */
export const Route = createFileRoute('/_authenticated/impostazioni-utente/aspetto')({
  component: SettingsAppearance,
})

import { createFileRoute, redirect } from '@tanstack/react-router'
import { SettingsRicerca } from '@/features/settings/ricerca'

export const Route = createFileRoute('/_authenticated/setup/_impostazioni/web-search')({
  beforeLoad: ({ context }) => {
    if (!context.me.isAdmin) throw redirect({ to: '/403' })
  },
  component: SettingsRicerca,
})

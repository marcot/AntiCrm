import { createFileRoute, redirect } from '@tanstack/react-router'
import { SettingsSharePoint } from '@/features/settings/sharepoint'

export const Route = createFileRoute('/_authenticated/setup/_impostazioni/sharepoint')({
  beforeLoad: ({ context }) => {
    if (!context.me.isAdmin) throw redirect({ to: '/403' })
  },
  component: SettingsSharePoint,
})

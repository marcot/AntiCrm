import { createFileRoute, redirect } from '@tanstack/react-router'
import { SettingsOffice365 } from '@/features/settings/office365'

export const Route = createFileRoute(
  '/_authenticated/setup/_impostazioni/office365'
)({
  beforeLoad: ({ context }) => {
    if (!context.me.isAdmin) throw redirect({ to: '/403' })
  },
  component: SettingsOffice365,
})

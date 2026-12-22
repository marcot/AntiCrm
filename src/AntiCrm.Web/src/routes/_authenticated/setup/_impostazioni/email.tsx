import { createFileRoute, redirect } from '@tanstack/react-router'
import { SettingsEmail } from '@/features/settings/email'

export const Route = createFileRoute('/_authenticated/setup/_impostazioni/email')({
  beforeLoad: ({ context }) => {
    if (!context.me.isAdmin) throw redirect({ to: '/403' })
  },
  component: SettingsEmail,
})

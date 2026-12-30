import { createFileRoute, redirect } from '@tanstack/react-router'
import { SettingsWhatsApp } from '@/features/settings/whatsapp'

export const Route = createFileRoute('/_authenticated/setup/_impostazioni/whatsapp')({
  beforeLoad: ({ context }) => {
    if (!context.me.isAdmin) throw redirect({ to: '/403' })
  },
  component: SettingsWhatsApp,
})

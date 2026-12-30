import { createFileRoute, redirect } from '@tanstack/react-router'
import { SettingsModello } from '@/features/settings/modello'

export const Route = createFileRoute('/_authenticated/setup/_impostazioni/model')({
  beforeLoad: ({ context }) => {
    if (!context.me.isAdmin) throw redirect({ to: '/403' })
  },
  component: SettingsModello,
})

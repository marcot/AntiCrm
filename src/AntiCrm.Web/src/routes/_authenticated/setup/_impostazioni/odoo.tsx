import { createFileRoute, redirect } from '@tanstack/react-router'
import { SettingsOdoo } from '@/features/settings/odoo'

export const Route = createFileRoute(
  '/_authenticated/setup/_impostazioni/odoo'
)({
  beforeLoad: ({ context }) => {
    if (!context.me.isAdmin) throw redirect({ to: '/403' })
  },
  component: SettingsOdoo,
})

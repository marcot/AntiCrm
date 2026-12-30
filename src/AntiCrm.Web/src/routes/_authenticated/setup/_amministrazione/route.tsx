import { createFileRoute, Outlet, redirect } from '@tanstack/react-router'

/** Le pagine di amministrazione del setup sono riservate agli amministratori. */
export const Route = createFileRoute('/_authenticated/setup/_amministrazione')({
  beforeLoad: ({ context }) => {
    if (!context.me.isAdmin) throw redirect({ to: '/403' })
  },
  component: Outlet,
})

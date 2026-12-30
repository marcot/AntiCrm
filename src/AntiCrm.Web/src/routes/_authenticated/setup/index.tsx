import { createFileRoute, redirect } from '@tanstack/react-router'

export const Route = createFileRoute('/_authenticated/setup/')({
  beforeLoad: ({ context }) => {
    throw redirect({
      to: context.me.isAdmin ? '/setup/users' : '/impostazioni-utente',
    })
  },
})

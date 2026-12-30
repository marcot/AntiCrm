import { createFileRoute, redirect } from '@tanstack/react-router'

/** L'indice dell'area rimanda alla prima sezione (Cambia password). */
export const Route = createFileRoute('/_authenticated/impostazioni-utente/')({
  beforeLoad: () => {
    throw redirect({ to: '/impostazioni-utente/password' })
  },
})

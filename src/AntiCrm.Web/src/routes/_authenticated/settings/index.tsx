import { createFileRoute, redirect } from '@tanstack/react-router'

/** Le impostazioni personali vivono ora in /impostazioni-utente. */
export const Route = createFileRoute('/_authenticated/settings/')({
  beforeLoad: () => {
    throw redirect({ href: `${import.meta.env.BASE_URL}impostazioni-utente` })
  },
})

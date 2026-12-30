import { createFileRoute, redirect } from '@tanstack/react-router'

/** Il wizard di import è passato sotto /setup. */
export const Route = createFileRoute('/_authenticated/import/')({
  beforeLoad: () => {
    throw redirect({ href: `${import.meta.env.BASE_URL}setup/import` })
  },
})

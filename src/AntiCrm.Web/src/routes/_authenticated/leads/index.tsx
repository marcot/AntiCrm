import { createFileRoute, redirect } from '@tanstack/react-router'

/** URL precedente: Lead è un oggetto di sistema dell'Object Manager. */
export const Route = createFileRoute('/_authenticated/leads/')({
  beforeLoad: () => {
    throw redirect({ to: '/objects/$name', params: { name: 'lead' } })
  },
})

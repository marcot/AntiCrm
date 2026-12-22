import { createFileRoute, redirect } from '@tanstack/react-router'

/** URL precedente: Opportunità è un oggetto di sistema dell'Object Manager. */
export const Route = createFileRoute('/_authenticated/opportunities/')({
  beforeLoad: () => {
    throw redirect({ to: '/objects/$name', params: { name: 'opportunita' } })
  },
})

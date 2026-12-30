import { createFileRoute, redirect } from '@tanstack/react-router'

/** URL precedente: I campi custom sono nell’Object Manager, nella scheda di ciascun oggetto. */
export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/fields'
)({
  beforeLoad: () => {
    throw redirect({
      to: '/setup/object-manager/$name',
      params: { name: 'azienda' },
    })
  },
})

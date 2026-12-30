import { createFileRoute, redirect } from '@tanstack/react-router'

/** URL precedente: I campi calcolati sono nell’Object Manager, nella scheda di ciascun oggetto. */
export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/calculated-fields'
)({
  beforeLoad: () => {
    throw redirect({ to: '/setup/object-manager' })
  },
})

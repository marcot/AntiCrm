import { createFileRoute, redirect } from '@tanstack/react-router'

/** URL precedente: Oggetti custom sono nell’Object Manager. */
export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/objects'
)({
  beforeLoad: () => {
    throw redirect({ to: '/setup/object-manager' })
  },
})

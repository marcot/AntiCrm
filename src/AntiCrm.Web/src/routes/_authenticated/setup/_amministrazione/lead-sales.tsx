import { createFileRoute, redirect } from '@tanstack/react-router'

/** URL precedente: le pagine sono state separate in Lead e Consensi. */
export const Route = createFileRoute('/_authenticated/setup/_amministrazione/lead-sales')({
  beforeLoad: () => {
    throw redirect({ to: '/setup/lead' })
  },
})

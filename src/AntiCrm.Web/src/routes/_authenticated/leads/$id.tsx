import { createFileRoute, redirect } from '@tanstack/react-router'

/** URL precedente della scheda lead: il lead è un record dell'oggetto di sistema «lead». */
export const Route = createFileRoute('/_authenticated/leads/$id')({
  beforeLoad: ({ params }) => {
    throw redirect({ to: '/objects/$name/$id', params: { name: 'lead', id: params.id } })
  },
})

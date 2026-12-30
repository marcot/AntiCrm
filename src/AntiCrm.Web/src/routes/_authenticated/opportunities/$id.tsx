import { createFileRoute, redirect } from '@tanstack/react-router'

/** URL precedente della scheda opportunità: è un record dell'oggetto di sistema «opportunita». */
export const Route = createFileRoute('/_authenticated/opportunities/$id')({
  beforeLoad: ({ params }) => {
    throw redirect({ to: '/objects/$name/$id', params: { name: 'opportunita', id: params.id } })
  },
})

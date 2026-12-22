import { createFileRoute, redirect } from '@tanstack/react-router'

/** Compatibilità per i vecchi URL dei dettagli job. */
export const Route = createFileRoute('/_authenticated/activities/$id')({
  beforeLoad: ({ params }) => {
    throw redirect({ to: '/jobs/$id', params: { id: params.id } })
  },
})

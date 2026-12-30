import { createFileRoute, redirect } from '@tanstack/react-router'

/** I dettagli dei lotti di import sono passati sotto /setup. */
export const Route = createFileRoute('/_authenticated/import/$')({
  beforeLoad: ({ params }) => {
    throw redirect({ href: `${import.meta.env.BASE_URL}setup/import/${params._splat ?? ''}` })
  },
})

import { createFileRoute, redirect } from '@tanstack/react-router'

/** Vecchie URL dell'area amministrazione: ora vivono sotto /setup. */
export const Route = createFileRoute('/_authenticated/admin/$')({
  beforeLoad: ({ params }) => {
    throw redirect({ href: `${import.meta.env.BASE_URL}setup/${params._splat ?? ''}` })
  },
})

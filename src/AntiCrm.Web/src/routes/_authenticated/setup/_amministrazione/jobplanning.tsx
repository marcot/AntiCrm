import { createFileRoute, redirect } from '@tanstack/react-router'

/** Mantiene i vecchi link alla pagina dopo lo spostamento nell'area Jobs. */
export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/jobplanning'
)({
  beforeLoad: () => {
    throw redirect({ to: '/jobplanning' })
  },
})

import { createFileRoute, redirect } from '@tanstack/react-router'

/** Compatibilità per il vecchio link amministrativo alla pianificazione. */
export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/activityplanning'
)({
  beforeLoad: () => {
    throw redirect({ to: '/jobplanning' })
  },
})

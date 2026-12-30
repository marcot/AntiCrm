import { createFileRoute, redirect } from '@tanstack/react-router'

/** Compatibilità per il vecchio URL della pianificazione. */
export const Route = createFileRoute('/_authenticated/activityplanning')({
  beforeLoad: () => {
    throw redirect({ to: '/jobplanning' })
  },
})

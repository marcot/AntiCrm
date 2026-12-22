import { createFileRoute, redirect } from '@tanstack/react-router'

/** Compatibilità per i vecchi URL: i job ora vivono sotto /jobs. */
export const Route = createFileRoute('/_authenticated/activities/')({
  beforeLoad: () => {
    throw redirect({ to: '/jobs' })
  },
})

import { createFileRoute } from '@tanstack/react-router'
import { JobsPage } from '@/features/arricchimento/attivita'

export const Route = createFileRoute('/_authenticated/jobs/')({
  component: JobsPage,
})

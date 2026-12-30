import { createFileRoute } from '@tanstack/react-router'
import { JobPage } from '@/features/arricchimento/attivita'

export const Route = createFileRoute('/_authenticated/jobs/$id')({
  component: () => {
    const { id } = Route.useParams()
    return <JobPage id={Number(id)} />
  },
})

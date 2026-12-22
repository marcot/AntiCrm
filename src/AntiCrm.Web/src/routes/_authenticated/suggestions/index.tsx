import { z } from 'zod'
import { createFileRoute } from '@tanstack/react-router'
import { PropostePage } from '@/features/arricchimento/proposte'

export const Route = createFileRoute('/_authenticated/suggestions/')({
  validateSearch: z.object({
    job: z.coerce.number().int().optional(),
    proposta: z.coerce.number().int().optional(),
  }),
  component: () => {
    const { job, proposta } = Route.useSearch()
    return <PropostePage jobId={job} propostaId={proposta} />
  },
})

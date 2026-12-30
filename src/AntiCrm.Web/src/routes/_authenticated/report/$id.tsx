import { createFileRoute } from '@tanstack/react-router'
import { ReportVisualizzazionePage } from '@/features/report/visualizzazione'

export const Route = createFileRoute('/_authenticated/report/$id')({
  component: ReportRoute,
})

function ReportRoute() {
  const { id } = Route.useParams()
  return <ReportVisualizzazionePage key={id} id={id} />
}

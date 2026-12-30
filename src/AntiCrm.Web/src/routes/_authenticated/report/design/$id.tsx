import { createFileRoute } from '@tanstack/react-router'
import { ReportDesignPage } from '@/features/report/pagina'

export const Route = createFileRoute('/_authenticated/report/design/$id')({
  component: ReportDesignRoute,
})

function ReportDesignRoute() {
  const { id } = Route.useParams()
  return <ReportDesignPage key={id} reportId={id} />
}

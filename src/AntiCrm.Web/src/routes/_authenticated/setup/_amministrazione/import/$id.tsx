import { createFileRoute } from '@tanstack/react-router'
import { LottoPage } from '@/features/import'

export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/import/$id'
)({
  component: LottoImportPage,
})

// eslint-disable-next-line react-refresh/only-export-components
function LottoImportPage() {
  const { id } = Route.useParams()
  return <LottoPage id={Number(id)} />
}

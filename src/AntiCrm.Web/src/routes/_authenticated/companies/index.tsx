import { createFileRoute } from '@tanstack/react-router'
import { AziendeList } from '@/features/aziende'
import { listSearchSchema } from '@/features/entita/query-state'

export const Route = createFileRoute('/_authenticated/companies/')({
  validateSearch: listSearchSchema,
  component: Pagina,
})

function Pagina() {
  const search = Route.useSearch()
  const navigate = Route.useNavigate()
  return <AziendeList search={search} onSearch={(s) => navigate({ search: s })} />
}

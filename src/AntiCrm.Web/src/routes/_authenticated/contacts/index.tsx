import { createFileRoute } from '@tanstack/react-router'
import { ContattiList } from '@/features/contatti'
import { listSearchSchema } from '@/features/entita/query-state'

export const Route = createFileRoute('/_authenticated/contacts/')({
  validateSearch: listSearchSchema,
  component: Pagina,
})

function Pagina() {
  const search = Route.useSearch()
  const navigate = Route.useNavigate()
  return <ContattiList search={search} onSearch={(s) => navigate({ search: s })} />
}

import { createFileRoute } from '@tanstack/react-router'
import { listSearchSchema } from '@/features/entita/query-state'
import { ListaOggetto } from '@/features/oggetti/pagine'

export const Route = createFileRoute('/_authenticated/objects/$name/')({
  validateSearch: listSearchSchema,
  component: OggettoListaRoute,
})

// eslint-disable-next-line react-refresh/only-export-components
function OggettoListaRoute() {
  const { name } = Route.useParams()
  const search = Route.useSearch()
  const navigate = Route.useNavigate()
  return (
    <ListaOggetto
      key={name}
      name={name}
      search={search}
      onSearch={(s) => navigate({ search: s })}
    />
  )
}

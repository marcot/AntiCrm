import { z } from 'zod'
import { createFileRoute } from '@tanstack/react-router'
import { RicercaPage } from '@/features/ricerca/pagina'

export const Route = createFileRoute('/_authenticated/search')({
  validateSearch: z.object({ q: z.string().optional() }),
  component: RicercaRoute,
})

// eslint-disable-next-line react-refresh/only-export-components
function RicercaRoute() {
  const { q = '' } = Route.useSearch()
  const navigate = Route.useNavigate()
  return (
    <RicercaPage
      q={q}
      onCerca={(testo, replace) =>
        navigate({ search: testo ? { q: testo } : {}, replace })
      }
    />
  )
}

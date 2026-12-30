import { createFileRoute } from '@tanstack/react-router'
import { AziendaPage } from '@/features/aziende/dettaglio'

export const Route = createFileRoute('/_authenticated/companies/$id')({
  component: () => {
    const { id } = Route.useParams()
    return <AziendaPage key={id} id={Number(id)} />
  },
})

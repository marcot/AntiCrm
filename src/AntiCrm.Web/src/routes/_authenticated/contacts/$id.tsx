import { createFileRoute } from '@tanstack/react-router'
import { ContattoPage } from '@/features/contatti/dettaglio'

export const Route = createFileRoute('/_authenticated/contacts/$id')({
  component: () => {
    const { id } = Route.useParams()
    return <ContattoPage key={id} id={Number(id)} />
  },
})

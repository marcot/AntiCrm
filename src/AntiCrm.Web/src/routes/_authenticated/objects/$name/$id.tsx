import { createFileRoute } from '@tanstack/react-router'
import { DettaglioOggetto } from '@/features/oggetti/pagine'

export const Route = createFileRoute('/_authenticated/objects/$name/$id')({
  component: OggettoDettaglioRoute,
})

// eslint-disable-next-line react-refresh/only-export-components
function OggettoDettaglioRoute() {
  const { name, id } = Route.useParams()
  return <DettaglioOggetto key={`${name}:${id}`} name={name} id={Number(id)} />
}

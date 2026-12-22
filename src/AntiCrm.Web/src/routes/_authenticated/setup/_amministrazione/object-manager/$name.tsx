import { createFileRoute } from '@tanstack/react-router'
import { DettaglioOggettoPage } from '@/features/object-manager/dettaglio-oggetto'

function DettaglioOggettoRoute() {
  const { name } = Route.useParams()
  return <DettaglioOggettoPage key={name} name={name} />
}

export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/object-manager/$name'
)({
  component: DettaglioOggettoRoute,
})

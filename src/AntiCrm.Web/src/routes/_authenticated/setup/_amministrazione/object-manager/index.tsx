import { createFileRoute } from '@tanstack/react-router'
import { ListaOggettiPage } from '@/features/object-manager/lista-oggetti'

export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/object-manager/'
)({
  component: ListaOggettiPage,
})

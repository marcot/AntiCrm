import { createFileRoute } from '@tanstack/react-router'
import { ListaEsclusionePage } from '@/features/blacklist/pagina'

export const Route = createFileRoute('/_authenticated/black-list')({
  component: ListaEsclusionePage,
})

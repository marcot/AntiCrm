import { createFileRoute } from '@tanstack/react-router'
import { VisualizzazioniRecentiPage } from '@/features/admin/visualizzazioni-recenti'

export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/recent-views'
)({
  component: VisualizzazioniRecentiPage,
})

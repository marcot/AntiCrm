import { createFileRoute } from '@tanstack/react-router'
import { DashboardDettaglioRotta } from '@/features/dashboard/pagina'

export const Route = createFileRoute('/_authenticated/dashboard/$id')({
  component: DashboardDettaglioRotta,
})

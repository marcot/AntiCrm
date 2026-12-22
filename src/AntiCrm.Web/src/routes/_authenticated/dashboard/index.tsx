import { createFileRoute } from '@tanstack/react-router'
import { DashboardElencoPage } from '@/features/dashboard/pagina'

export const Route = createFileRoute('/_authenticated/dashboard/')({
  component: DashboardElencoPage,
})

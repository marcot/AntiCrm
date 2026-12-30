import { createFileRoute } from '@tanstack/react-router'
import { AggiornamentoMassivoAdminPage } from '@/features/admin/aggiornamento-massivo-admin'

export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/aggiornamento-massivo'
)({
  component: AggiornamentoMassivoAdminPage,
})

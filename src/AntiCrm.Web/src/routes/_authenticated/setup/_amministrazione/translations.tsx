import { createFileRoute } from '@tanstack/react-router'
import { TraduzioniPage } from '@/features/admin/traduzioni'

export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/translations'
)({
  component: TraduzioniPage,
})

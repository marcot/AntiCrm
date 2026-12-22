import { createFileRoute } from '@tanstack/react-router'
import { DangerZonePage } from '@/features/admin/danger'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/danger')({
  component: DangerZonePage,
})

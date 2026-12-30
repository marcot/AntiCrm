import { createFileRoute } from '@tanstack/react-router'
import { LogSistemaPage } from '@/features/admin/log-sistema'

export const Route = createFileRoute(
  '/_authenticated/setup/_amministrazione/system-logs'
)({
  component: LogSistemaPage,
})

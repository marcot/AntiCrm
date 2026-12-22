import { createFileRoute } from '@tanstack/react-router'
import { QuerypadPage } from '@/features/admin/querypad'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/querypad')({
  component: QuerypadPage,
})

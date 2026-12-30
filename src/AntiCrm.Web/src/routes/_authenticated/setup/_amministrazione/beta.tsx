import { createFileRoute } from '@tanstack/react-router'
import { BetaPage } from '@/features/admin/beta'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/beta')({
  component: BetaPage,
})

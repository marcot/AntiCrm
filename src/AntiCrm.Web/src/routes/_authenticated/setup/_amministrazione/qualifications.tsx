import { createFileRoute } from '@tanstack/react-router'
import { QualifichePage } from '@/features/admin/qualifiche'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/qualifications')({
  component: QualifichePage,
})

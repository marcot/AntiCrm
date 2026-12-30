import { createFileRoute } from '@tanstack/react-router'
import { ReportElencoPage } from '@/features/report/elenco'

export const Route = createFileRoute('/_authenticated/report/')({
  component: ReportElencoPage,
})

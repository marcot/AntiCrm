import { createFileRoute } from '@tanstack/react-router'
import { AzioniRecordPage } from '@/features/admin/azioni-record'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/actions')({
  component: AzioniRecordPage,
})

import { createFileRoute } from '@tanstack/react-router'
import { RegoleValidazionePage } from '@/features/admin/regole-validazione'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/validation-rules')({
  component: RegoleValidazionePage,
})

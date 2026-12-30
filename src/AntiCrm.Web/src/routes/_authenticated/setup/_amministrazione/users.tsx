import { createFileRoute } from '@tanstack/react-router'
import { UtentiPage } from '@/features/admin/utenti'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/users')({
  component: UtentiPage,
})

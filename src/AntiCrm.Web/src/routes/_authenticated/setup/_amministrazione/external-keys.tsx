import { createFileRoute } from '@tanstack/react-router'
import { ChiaviPage } from '@/features/admin/chiavi'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/external-keys')({
  component: ChiaviPage,
})

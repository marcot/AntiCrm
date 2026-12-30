import { createFileRoute } from '@tanstack/react-router'
import { ChiaviApiPage } from '@/features/admin/chiavi-api'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/api-keys')({
  component: ChiaviApiPage,
})

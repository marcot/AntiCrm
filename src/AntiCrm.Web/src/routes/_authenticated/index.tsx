import { createFileRoute } from '@tanstack/react-router'
import { HomePage } from '@/features/dashboard/home'

export const Route = createFileRoute('/_authenticated/')({
  component: HomePage,
})

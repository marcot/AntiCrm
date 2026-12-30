import { createFileRoute } from '@tanstack/react-router'
import { GuidaPage } from '@/features/guida'

export const Route = createFileRoute('/_authenticated/guide')({
  component: GuidaPage,
})

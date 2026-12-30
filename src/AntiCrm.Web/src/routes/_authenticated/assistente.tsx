import { createFileRoute } from '@tanstack/react-router'
import { AssistentePage } from '@/features/assistente/assistente-ai'

export const Route = createFileRoute('/_authenticated/assistente')({
  component: AssistentePage,
})

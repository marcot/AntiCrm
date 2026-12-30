import { createFileRoute } from '@tanstack/react-router'
import { RuoliCercatiPage } from '@/features/arricchimento/ruoli'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/roles')({
  component: RuoliCercatiPage,
})

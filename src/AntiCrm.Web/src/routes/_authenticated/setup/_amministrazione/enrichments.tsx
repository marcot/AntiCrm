import { createFileRoute } from '@tanstack/react-router'
import { ImpostazioniArricchimentoPage } from '@/features/arricchimento/impostazioni'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/enrichments')({
  component: ImpostazioniArricchimentoPage,
})

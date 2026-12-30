import { createFileRoute } from '@tanstack/react-router'
import { WhatsAppSection } from '@/features/impostazioni-utente/whatsapp'

export const Route = createFileRoute('/_authenticated/impostazioni-utente/whatsapp')({
  component: WhatsAppSection,
})

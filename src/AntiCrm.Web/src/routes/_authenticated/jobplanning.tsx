import { createFileRoute } from '@tanstack/react-router'
import { PianificazioniPage } from '@/features/arricchimento/impostazioni'

/** La pianificazione è consultabile da tutti; la gestione resta protetta lato UI e API per gli Admin. */
export const Route = createFileRoute('/_authenticated/jobplanning')({ component: PianificazioniPage })

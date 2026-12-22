import { createFileRoute, redirect } from '@tanstack/react-router'

/**
 * L'Aspetto è un'impostazione per utente: la pagina è stata spostata nell'area
 * «Impostazioni utente». Questa route resta solo come redirect per i vecchi link.
 */
export const Route = createFileRoute('/_authenticated/setup/_impostazioni/appearance')({
  beforeLoad: () => {
    throw redirect({ to: '/impostazioni-utente/aspetto' })
  },
})

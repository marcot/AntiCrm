import { createFileRoute, redirect } from '@tanstack/react-router'

// Vecchie URL delle impostazioni: quelle personali ora stanno in
// /impostazioni-utente, le altre sotto /setup.
const IMPOSTAZIONI_UTENTE = new Set(['account', 'linkedin', 'condivisione'])

export const Route = createFileRoute('/_authenticated/settings/$')({
  beforeLoad: ({ params }) => {
    const splat = params._splat ?? ''
    const sezione = splat.split('/')[0]
    const target = IMPOSTAZIONI_UTENTE.has(sezione)
      ? 'impostazioni-utente'
      : `setup/${splat}`
    throw redirect({ href: `${import.meta.env.BASE_URL}${target}` })
  },
})

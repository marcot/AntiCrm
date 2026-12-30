import { createFileRoute, redirect } from '@tanstack/react-router'

// Il Cestino ora è per tutti gli utenti: il vecchio indirizzo di Setup porta alla nuova pagina.
export const Route = createFileRoute('/_authenticated/setup/_amministrazione/cestino')({
  beforeLoad: () => {
    throw redirect({ to: '/cestino' })
  },
})

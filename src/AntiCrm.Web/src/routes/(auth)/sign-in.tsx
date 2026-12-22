import { z } from 'zod'
import { createFileRoute, redirect } from '@tanstack/react-router'
import { meQuery } from '@/stores/auth-store'
import { SignIn } from '@/features/auth/sign-in'

const searchSchema = z.object({
  redirect: z.string().optional(),
})

export const Route = createFileRoute('/(auth)/sign-in')({
  beforeLoad: async ({ context, search }) => {
    const me = await context.queryClient.ensureQueryData(meQuery)
    if (!me) return

    const destinazione = search.redirect
    const percorsoInterno =
      destinazione &&
      /^\/(?![/\\])/.test(destinazione) &&
      destinazione !== '/sign-in'
        ? destinazione
        : '/'
    throw redirect({ to: percorsoInterno, replace: true })
  },
  component: SignIn,
  validateSearch: searchSchema,
})

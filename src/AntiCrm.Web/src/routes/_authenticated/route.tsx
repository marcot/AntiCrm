import { createFileRoute, redirect } from '@tanstack/react-router'
import { meQuery } from '@/stores/auth-store'
import { AuthenticatedLayout } from '@/components/layout/authenticated-layout'

export const Route = createFileRoute('/_authenticated')({
  beforeLoad: async ({ context, location }) => {
    const me = await context.queryClient.ensureQueryData(meQuery)
    if (!me) throw redirect({ to: '/sign-in', search: { redirect: location.href } })
    return { me }
  },
  component: AuthenticatedLayout,
})

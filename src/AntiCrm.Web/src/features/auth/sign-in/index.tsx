import { useState } from 'react'
import { z } from 'zod'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Loader2, LogIn } from 'lucide-react'
import { api, errorMessage, refreshCsrf, type Me } from '@/lib/api'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Form,
  FormControl,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { PasswordInput } from '@/components/password-input'
import { AuthLayout } from '../auth-layout'

const schema = z.object({
  email: z.email('Inserisci un indirizzo email valido'),
  password: z.string().min(1, 'Inserisci la password'),
  ricordami: z.boolean(),
})

export function SignIn() {
  const { redirect } = useSearch({ from: '/(auth)/sign-in' })
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { t } = useI18n()
  const [errore, setErrore] = useState<string | null>(null)
  const form = useForm<z.infer<typeof schema>>({
    resolver: zodResolver(schema),
    defaultValues: { email: '', password: '', ricordami: false },
  })

  async function onSubmit(data: z.infer<typeof schema>) {
    setErrore(null)
    try {
      const { data: me } = await api.post<Me>('/auth/login', data)
      await refreshCsrf()
      queryClient.setQueryData(['me'], me)
      navigate({
        // Solo percorsi interni: «//sito.esterno» e «/\\sito» non lo sono.
        to: redirect && /^\/(?![/\\])/.test(redirect) ? redirect : '/',
        replace: true,
      })
    } catch (e) {
      setErrore(errorMessage(e, t('auth.signInFailed')))
    }
  }

  return (
    <AuthLayout showcase>
      <Card className='w-full gap-5 border-0 bg-transparent p-0 shadow-none'>
        <CardHeader className='px-0'>
          <CardTitle>
            <h1 className='text-2xl font-semibold tracking-tight'>
              {t('auth.signIn')}
            </h1>
          </CardTitle>
          <CardDescription>{t('auth.signInDescription')}</CardDescription>
        </CardHeader>
        <CardContent className='px-0'>
          <Form {...form}>
            <form
              onSubmit={form.handleSubmit(onSubmit)}
              className='grid gap-4'
              noValidate
            >
              {errore && (
                <Alert variant='destructive' role='alert'>
                  <AlertDescription>{errore}</AlertDescription>
                </Alert>
              )}
              <FormField
                control={form.control}
                name='email'
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('auth.email')}</FormLabel>
                    <FormControl>
                      <Input
                        className='h-10'
                        type='email'
                        autoComplete='username'
                        placeholder='nome@azienda.it'
                        {...field}
                      />
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />
              <FormField
                control={form.control}
                name='password'
                render={({ field }) => (
                  <FormItem>
                    <div className='flex items-center justify-between'>
                      <FormLabel>{t('auth.password')}</FormLabel>
                      <Link
                        to='/forgot-password'
                        className='text-sm font-medium text-muted-foreground underline-offset-4 hover:underline'
                      >
                        {t('auth.forgotPassword')}
                      </Link>
                    </div>
                    <FormControl>
                      <PasswordInput
                        className='[&_input]:h-10'
                        autoComplete='current-password'
                        {...field}
                      />
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />
              <FormField
                control={form.control}
                name='ricordami'
                render={({ field }) => (
                  <FormItem className='flex items-center gap-2'>
                    <FormControl>
                      <Checkbox
                        checked={field.value}
                        onCheckedChange={(v) => field.onChange(v === true)}
                      />
                    </FormControl>
                    <FormLabel className='font-normal'>
                      {t('auth.rememberMeDevice')}
                    </FormLabel>
                  </FormItem>
                )}
              />
              <Button
                className='mt-3 h-10 w-full'
                disabled={form.formState.isSubmitting}
              >
                {form.formState.isSubmitting ? (
                  <Loader2 className='animate-spin' />
                ) : (
                  <LogIn />
                )}
                {t('auth.signIn')}
              </Button>
            </form>
          </Form>
        </CardContent>
      </Card>
    </AuthLayout>
  )
}

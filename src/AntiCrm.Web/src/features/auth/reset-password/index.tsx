import { useState } from 'react'
import { z } from 'zod'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { Link, useSearch } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { CheckCircle2, Loader2 } from 'lucide-react'
import { api, errorMessage } from '@/lib/api'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import {
  Form,
  FormControl,
  FormDescription,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'
import { PasswordInput } from '@/components/password-input'
import { AuthLayout } from '../auth-layout'

const schema = z
  .object({
    password: z.string().min(12, 'Almeno 12 caratteri'),
    conferma: z.string(),
  })
  .refine((d) => d.password === d.conferma, {
    message: 'Le password non coincidono',
    path: ['conferma'],
  })

export function ResetPassword() {
  const { email, token, invito } = useSearch({ from: '/(auth)/reset-password' })
  const { t } = useI18n()
  const [fatto, setFatto] = useState(false)
  const [errore, setErrore] = useState<string | null>(null)
  const form = useForm<z.infer<typeof schema>>({
    resolver: zodResolver(schema),
    defaultValues: { password: '', conferma: '' },
  })

  async function onSubmit(data: z.infer<typeof schema>) {
    setErrore(null)
    try {
      await api.post('/auth/reset-password', {
        email,
        token,
        password: data.password,
      })
      setFatto(true)
    } catch (e) {
      setErrore(errorMessage(e))
    }
  }

  const titolo = invito ? t('auth.setPassword') : t('auth.newPassword')
  return (
    <AuthLayout>
      <Card className='w-full max-w-sm gap-4'>
        <CardHeader>
          <CardTitle>
            <h1 className='text-lg tracking-tight'>{titolo}</h1>
          </CardTitle>
          <CardDescription>{email}</CardDescription>
        </CardHeader>
        <CardContent>
          {!email || !token ? (
            <Alert variant='destructive' role='alert'>
              <AlertDescription>{t('auth.incompleteLink')}</AlertDescription>
            </Alert>
          ) : fatto ? (
            <div className='grid gap-4'>
              <Alert role='status'>
                <CheckCircle2 />
                <AlertDescription>{t('auth.passwordSet')}</AlertDescription>
              </Alert>
              <Button asChild>
                <Link to='/sign-in'>{t('auth.goToSignIn')}</Link>
              </Button>
            </div>
          ) : (
            <Form {...form}>
              <form
                onSubmit={form.handleSubmit(onSubmit)}
                className='grid gap-3'
                noValidate
              >
                {errore && (
                  <Alert variant='destructive' role='alert'>
                    <AlertDescription>
                      {errore}{' '}
                      <Link to='/forgot-password' className='underline'>
                        {t('auth.requestNewLink')}
                      </Link>
                    </AlertDescription>
                  </Alert>
                )}
                <FormField
                  control={form.control}
                  name='password'
                  render={({ field }) => (
                    <FormItem>
                      <FormLabel>{t('auth.password')}</FormLabel>
                      <FormControl>
                        <PasswordInput autoComplete='new-password' {...field} />
                      </FormControl>
                      <FormDescription>
                        {t('auth.passwordDescription')}
                      </FormDescription>
                      <FormMessage />
                    </FormItem>
                  )}
                />
                <FormField
                  control={form.control}
                  name='conferma'
                  render={({ field }) => (
                    <FormItem>
                      <FormLabel>{t('auth.repeatPassword')}</FormLabel>
                      <FormControl>
                        <PasswordInput autoComplete='new-password' {...field} />
                      </FormControl>
                      <FormMessage />
                    </FormItem>
                  )}
                />
                <Button className='mt-2' disabled={form.formState.isSubmitting}>
                  {form.formState.isSubmitting && (
                    <Loader2 className='animate-spin' />
                  )}
                  {t('auth.savePassword')}
                </Button>
              </form>
            </Form>
          )}
        </CardContent>
      </Card>
    </AuthLayout>
  )
}

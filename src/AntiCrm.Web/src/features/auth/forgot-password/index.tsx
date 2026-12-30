import { useState } from 'react'
import { z } from 'zod'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Loader2, MailCheck } from 'lucide-react'
import { api, errorMessage } from '@/lib/api'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardFooter,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import {
  Form,
  FormControl,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { AuthLayout } from '../auth-layout'

const schema = z.object({
  email: z.email('Inserisci un indirizzo email valido'),
})

export function ForgotPassword() {
  const { t } = useI18n()
  const [inviata, setInviata] = useState<string | null>(null)
  const [errore, setErrore] = useState<string | null>(null)
  const form = useForm<z.infer<typeof schema>>({
    resolver: zodResolver(schema),
    defaultValues: { email: '' },
  })

  async function onSubmit(data: z.infer<typeof schema>) {
    setErrore(null)
    try {
      const r = await api.post<{ message: string }>(
        '/auth/forgot-password',
        data
      )
      setInviata(r.data.message)
    } catch (e) {
      setErrore(errorMessage(e))
    }
  }

  return (
    <AuthLayout>
      <Card className='w-full max-w-sm gap-4'>
        <CardHeader>
          <CardTitle>
            <h1 className='text-lg tracking-tight'>
              {t('auth.forgotPasswordTitle')}
            </h1>
          </CardTitle>
          <CardDescription>
            {t('auth.forgotPasswordDescription')}
          </CardDescription>
        </CardHeader>
        <CardContent>
          {inviata ? (
            <Alert role='status'>
              <MailCheck />
              <AlertDescription>{inviata}</AlertDescription>
            </Alert>
          ) : (
            <Form {...form}>
              <form
                onSubmit={form.handleSubmit(onSubmit)}
                className='grid gap-3'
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
                          type='email'
                          autoComplete='email'
                          placeholder='nome@azienda.it'
                          {...field}
                        />
                      </FormControl>
                      <FormMessage />
                    </FormItem>
                  )}
                />
                <Button className='mt-2' disabled={form.formState.isSubmitting}>
                  {form.formState.isSubmitting && (
                    <Loader2 className='animate-spin' />
                  )}
                  {t('auth.sendLink')}
                </Button>
              </form>
            </Form>
          )}
        </CardContent>
        <CardFooter>
          <Link
            to='/sign-in'
            className='text-sm text-muted-foreground underline-offset-4 hover:underline'
          >
            {t('auth.backToSignIn')}
          </Link>
        </CardFooter>
      </Card>
    </AuthLayout>
  )
}

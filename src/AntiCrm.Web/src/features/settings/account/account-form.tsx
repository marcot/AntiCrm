import { z } from 'zod'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { useI18n } from '@/i18n/provider'
import { Loader2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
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

const schema = z
  .object({
    attuale: z.string().min(1, 'Inserisci la password attuale'),
    nuova: z.string().min(12, 'Almeno 12 caratteri'),
    conferma: z.string(),
  })
  .refine((d) => d.nuova === d.conferma, {
    message: 'Le password non coincidono',
    path: ['conferma'],
  })

export function AccountForm() {
  const { t } = useI18n()
  const form = useForm<z.infer<typeof schema>>({
    resolver: zodResolver(schema),
    defaultValues: { attuale: '', nuova: '', conferma: '' },
  })
  async function onSubmit(d: z.infer<typeof schema>) {
    try {
      await api.post('/auth/change-password', {
        attuale: d.attuale,
        nuova: d.nuova,
      })
      toast.success(t('account.passwordUpdated'))
      form.reset()
    } catch (e) {
      form.setError('attuale', { message: errorMessage(e) })
    }
  }
  return (
    <Form {...form}>
      <form
        onSubmit={form.handleSubmit(onSubmit)}
        className='grid max-w-md gap-4'
        noValidate
      >
        <FormField
          control={form.control}
          name='attuale'
          render={({ field }) => (
            <FormItem>
              <FormLabel>{t('account.currentPassword')}</FormLabel>
              <FormControl>
                <PasswordInput autoComplete='current-password' {...field} />
              </FormControl>
              <FormMessage />
            </FormItem>
          )}
        />
        <FormField
          control={form.control}
          name='nuova'
          render={({ field }) => (
            <FormItem>
              <FormLabel>{t('auth.newPassword')}</FormLabel>
              <FormControl>
                <PasswordInput autoComplete='new-password' {...field} />
              </FormControl>
              <FormDescription>{t('account.passwordMinimum')}</FormDescription>
              <FormMessage />
            </FormItem>
          )}
        />
        <FormField
          control={form.control}
          name='conferma'
          render={({ field }) => (
            <FormItem>
              <FormLabel>{t('account.repeatNewPassword')}</FormLabel>
              <FormControl>
                <PasswordInput autoComplete='new-password' {...field} />
              </FormControl>
              <FormMessage />
            </FormItem>
          )}
        />
        <Button
          type='submit'
          className='justify-self-start'
          disabled={form.formState.isSubmitting}
        >
          {form.formState.isSubmitting && <Loader2 className='animate-spin' />}
          {t('account.changePassword')}
        </Button>
      </form>
    </Form>
  )
}

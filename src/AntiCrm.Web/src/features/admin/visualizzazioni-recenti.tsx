import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

export function VisualizzazioniRecentiPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data, isLoading, error } = useQuery({
    queryKey: ['admin', 'visualizzazioni-recenti'],
    queryFn: async () =>
      (
        await api.get<{ limite: number; massimo: number }>(
          '/admin/visualizzazioni-recenti'
        )
      ).data,
  })
  const [limite, setLimite] = useState<string | null>(null)
  const valoreInput = limite ?? (data ? String(data.limite) : '')
  const salva = useMutation({
    mutationFn: async () =>
      api.put('/admin/visualizzazioni-recenti', {
        limite: Number(valoreInput),
      }),
    onSuccess: () => {
      toast.success(t('recentViews.saved'))
      qc.invalidateQueries({ queryKey: ['admin', 'visualizzazioni-recenti'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const massimo = data?.massimo ?? 200
  const valore = Number(valoreInput)
  const valido = Number.isInteger(valore) && valore >= 1 && valore <= massimo

  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-6 [&>*]:min-w-0'>
        <PageTitle
          title={t('recentViews.title')}
          desc={t('recentViews.description')}
        />
        {error ? (
          <p role='alert' className='text-sm text-destructive'>
            {errorMessage(error)}
          </p>
        ) : (
          <Card className='max-w-2xl'>
            <CardHeader>
              <CardTitle>{t('recentViews.cardTitle')}</CardTitle>
              <CardDescription>
                {t('recentViews.help', { massimo })}
              </CardDescription>
            </CardHeader>
            <CardContent className='grid gap-4'>
              <div className='grid max-w-xs gap-1.5'>
                <Label htmlFor='recent-views-limit'>
                  {t('recentViews.limitLabel')}
                </Label>
                <Input
                  id='recent-views-limit'
                  type='number'
                  min={1}
                  max={massimo}
                  value={valoreInput}
                  disabled={isLoading}
                  onChange={(e) => setLimite(e.target.value)}
                />
              </div>
              <p className='text-sm text-muted-foreground'>
                {t('recentViews.privacy')}
              </p>
              <Button
                className='w-fit'
                disabled={!valido || salva.isPending}
                onClick={() => salva.mutate()}
              >
                {t('common.save')}
              </Button>
            </CardContent>
          </Card>
        )}
      </Main>
    </>
  )
}

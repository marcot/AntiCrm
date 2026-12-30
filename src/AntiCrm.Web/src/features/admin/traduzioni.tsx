import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { RotateCcw, Save } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

type RigaTraduzione = {
  chiave: string
  lingua: string
  valore: string
  predefinito: string
  italiano: string
  inglese: string
  descrizione?: string
  personalizzata: boolean
}

type TraduzioniResponse = {
  lingua: string
  lingue: string[]
  righe: RigaTraduzione[]
}

export function TraduzioniPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [lingua, setLingua] = useState('en')
  const [nuovaLingua, setNuovaLingua] = useState('')
  const [cerca, setCerca] = useState('')
  const [draft, setDraft] = useState<Record<string, string>>({})
  const { data, isLoading, error } = useQuery({
    queryKey: ['admin-translations', lingua, cerca],
    queryFn: async () =>
      (
        await api.get<TraduzioniResponse>('/admin/translations', {
          params: { locale: lingua, search: cerca || undefined },
        })
      ).data,
  })

  useEffect(() => {
    // La query può cambiare locale o filtro: sincronizza le bozze con il nuovo dataset.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setDraft(
      Object.fromEntries(
        (data?.righe ?? []).map((row) => [row.chiave, row.valore])
      )
    )
  }, [data])

  const save = useMutation({
    mutationFn: async ({
      row,
      value,
    }: {
      row: RigaTraduzione
      value: string
    }) =>
      api.put(`/admin/translations/${encodeURIComponent(row.chiave)}`, {
        lingua,
        valore: value,
        descrizione: row.descrizione,
      }),
    onSuccess: () => {
      toast.success(t('translations.updated'))
      qc.invalidateQueries({ queryKey: ['admin-translations'] })
      qc.invalidateQueries({ queryKey: ['i18n', lingua] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const reset = useMutation({
    mutationFn: async (row: RigaTraduzione) =>
      api.delete(`/admin/translations/${encodeURIComponent(row.chiave)}`, {
        params: { locale: lingua },
      }),
    onSuccess: () => {
      toast.success(t('translations.resetDone'))
      qc.invalidateQueries({ queryKey: ['admin-translations'] })
      qc.invalidateQueries({ queryKey: ['i18n', lingua] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  function aggiungiLingua() {
    const value = nuovaLingua.trim().toLowerCase().replace('_', '-')
    if (!/^[a-z]{2,3}(?:-[a-z]{2,4})?$/.test(value)) return
    setLingua(value.split('-')[0])
    setNuovaLingua('')
  }

  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle
          title={t('translations.title')}
          desc={t('translations.description')}
        />
        <div className='flex flex-wrap items-end gap-3'>
          <label className='grid gap-1 text-sm'>
            <span className='font-medium'>{t('translations.locale')}</span>
            <select
              className='h-9 rounded-md border bg-background px-3'
              value={lingua}
              onChange={(e) => setLingua(e.target.value)}
            >
              {[...new Set([...(data?.lingue ?? ['it', 'en']), lingua])].map(
                (item) => (
                  <option key={item} value={item}>
                    {item}
                  </option>
                )
              )}
            </select>
          </label>
          <label className='grid min-w-52 gap-1 text-sm'>
            <span className='font-medium'>{t('common.search')}</span>
            <Input
              value={cerca}
              onChange={(e) => setCerca(e.target.value)}
              placeholder={t('translations.key')}
            />
          </label>
          <div className='flex gap-2'>
            <Input
              className='w-28'
              value={nuovaLingua}
              onChange={(e) => setNuovaLingua(e.target.value)}
              placeholder='fr'
              aria-label={t('translations.addLanguage')}
            />
            <Button type='button' variant='outline' onClick={aggiungiLingua}>
              {t('translations.addLanguage')}
            </Button>
          </div>
        </div>
        {error && (
          <p role='alert' className='text-sm text-destructive'>
            {errorMessage(error)}
          </p>
        )}
        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t('translations.key')}</TableHead>
                <TableHead>{t('translations.default')}</TableHead>
                <TableHead>{t('translations.value')}</TableHead>
                <TableHead className='w-28'>
                  {t('translations.custom')}
                </TableHead>
                <TableHead className='w-24'>
                  <span className='sr-only'>{t('common.save')}</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {isLoading && (
                <TableRow>
                  <TableCell colSpan={5}>{t('common.loading')}</TableCell>
                </TableRow>
              )}
              {!isLoading && !data?.righe.length && (
                <TableRow>
                  <TableCell colSpan={5}>
                    {t('translations.noEntries')}
                  </TableCell>
                </TableRow>
              )}
              {data?.righe.map((row) => {
                const value = draft[row.chiave] ?? row.valore
                return (
                  <TableRow key={row.chiave}>
                    <TableCell className='align-top font-mono text-xs'>
                      {row.chiave}
                    </TableCell>
                    <TableCell className='max-w-64 align-top text-muted-foreground'>
                      {row.predefinito}
                    </TableCell>
                    <TableCell className='min-w-72'>
                      <Input
                        value={value}
                        onChange={(e) =>
                          setDraft((current) => ({
                            ...current,
                            [row.chiave]: e.target.value,
                          }))
                        }
                      />
                    </TableCell>
                    <TableCell className='align-top text-xs'>
                      {row.personalizzata ? '✓' : ''}
                    </TableCell>
                    <TableCell className='align-top'>
                      <div className='flex gap-1'>
                        <Button
                          size='icon'
                          variant='ghost'
                          title={t('common.save')}
                          aria-label={t('common.save')}
                          onClick={() => save.mutate({ row, value })}
                          disabled={save.isPending}
                        >
                          <Save />
                        </Button>
                        {row.personalizzata && (
                          <Button
                            size='icon'
                            variant='ghost'
                            title={t('translations.reset')}
                            aria-label={t('translations.reset')}
                            onClick={() => reset.mutate(row)}
                            disabled={reset.isPending}
                          >
                            <RotateCcw />
                          </Button>
                        )}
                      </div>
                    </TableCell>
                  </TableRow>
                )
              })}
            </TableBody>
          </Table>
        </div>
      </Main>
    </>
  )
}

import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { ArrowDown, ArrowUp, GripVertical, RotateCcw, Save } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Card,
  CardDescription,
  CardHeader,
  CardTitle,
} from '@/components/ui/card'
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

type CategoriaRuoli = { priorita: number; nome: string; esempi: string[] }
type Ruoli = {
  modificabile: boolean
  ordinePredefinito: string[]
  ruoli: CategoriaRuoli[]
}

/**
 * Le categorie di ruolo che «Trova referenti» cerca sulla pagina LinkedIn aziendale (fonte: People.cs).
 * L'ordine è la priorità con cui i referenti vengono proposti e si cambia con il trascinamento
 * (o con i pulsanti su/giù, per la tastiera); lo salva chi amministra.
 */
export function RuoliCercatiPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data } = useQuery({
    queryKey: ['arricchimenti', 'ruoli'],
    queryFn: async () => (await api.get<Ruoli>('/arricchimenti/ruoli')).data,
  })
  const [ordineLocale, setOrdineLocale] = useState<string[] | null>(null)
  const [trascinato, setTrascinato] = useState<number | null>(null)
  const [sopra, setSopra] = useState<number | null>(null)
  // L'ordine mostrato è quello locale (trascinamento non ancora salvato) o quello salvato sul server.
  const ordine = ordineLocale ?? (data?.ruoli ?? []).map((r) => r.nome)
  const perNome = new Map((data?.ruoli ?? []).map((r) => [r.nome, r]))
  const ruoli = ordine.map((n) => perNome.get(n)!).filter(Boolean)

  const modificabile = data?.modificabile ?? false
  const modificato =
    !!data && ordine.join('|') !== data.ruoli.map((r) => r.nome).join('|')

  const sposta = (da: number, a: number) => {
    if (a < 0 || a >= ruoli.length || da === a) return
    const copia = [...ordine]
    const [x] = copia.splice(da, 1)
    copia.splice(a, 0, x!)
    setOrdineLocale(copia)
  }

  const salva = useMutation({
    mutationFn: async (elenco: string[]) =>
      api.put('/admin/ruoli', { ordine: elenco }),
    onSuccess: () => {
      toast.success(t('roles.saved'))
      setOrdineLocale(null)
      qc.invalidateQueries({ queryKey: ['arricchimenti', 'ruoli'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*:not(:first-child)]:min-w-0'>
        <PageTitle title={t('nav.roles')} desc={t('roles.description')} />

        <Card>
          <CardHeader className='flex flex-row flex-wrap items-start justify-between gap-3'>
            <div>
              <CardTitle>
                <h2>{t('roles.howTo')}</h2>
              </CardTitle>
              <CardDescription>
                {t('roles.instructions')}{' '}
                {modificabile
                  ? t('roles.instructionsEditable')
                  : t('roles.instructionsManaged')}
              </CardDescription>
            </div>
            {modificabile && (
              <div className='flex flex-wrap gap-2'>
                <Button
                  variant='outline'
                  onClick={() => salva.mutate(data?.ordinePredefinito ?? [])}
                  disabled={salva.isPending}
                >
                  <RotateCcw />
                  {t('roles.original')}
                </Button>
                <Button
                  onClick={() => salva.mutate(ordine)}
                  disabled={!modificato || salva.isPending}
                >
                  <Save />
                  {t('roles.saveOrder')}
                </Button>
              </div>
            )}
          </CardHeader>
        </Card>

        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead scope='col' className='w-10'>
                  <span className='sr-only'>{t('roles.drag')}</span>
                </TableHead>
                <TableHead scope='col' className='w-24'>
                  {t('roles.priority')}
                </TableHead>
                <TableHead scope='col'>{t('roles.category')}</TableHead>
                <TableHead scope='col'>{t('roles.searched')}</TableHead>
                {modificabile && (
                  <TableHead scope='col' className='w-24'>
                    <span className='sr-only'>{t('roles.move')}</span>
                  </TableHead>
                )}
              </TableRow>
            </TableHeader>
            <TableBody>
              {ruoli.map((c, i) => (
                <TableRow
                  key={c.nome}
                  draggable={modificabile}
                  onDragStart={() => setTrascinato(i)}
                  onDragOver={(e) => {
                    if (!modificabile || trascinato === null) return
                    e.preventDefault()
                    setSopra(i)
                  }}
                  onDrop={(e) => {
                    if (!modificabile) return
                    e.preventDefault()
                    if (trascinato !== null) sposta(trascinato, i)
                    setTrascinato(null)
                    setSopra(null)
                  }}
                  onDragEnd={() => {
                    setTrascinato(null)
                    setSopra(null)
                  }}
                  className={`${trascinato === i ? 'opacity-50' : ''} ${sopra === i && trascinato !== null && trascinato !== i ? 'border-t-2 border-primary' : ''}`}
                >
                  <TableCell className='text-muted-foreground'>
                    {modificabile && (
                      <GripVertical
                        className='size-4 cursor-grab'
                        aria-hidden
                      />
                    )}
                  </TableCell>
                  <TableCell className='tabular-nums'>{i + 1}</TableCell>
                  <TableCell className='font-medium'>{c.nome}</TableCell>
                  <TableCell>
                    <div className='flex flex-wrap gap-1'>
                      {c.esempi.map((e) => (
                        <Badge key={e} variant='outline'>
                          {e}
                        </Badge>
                      ))}
                    </div>
                  </TableCell>
                  {modificabile && (
                    <TableCell>
                      <div className='flex gap-1'>
                        <Button
                          variant='ghost'
                          size='icon'
                          className='size-7'
                          disabled={i === 0}
                          aria-label={t('roles.moveUp', { name: c.nome })}
                          onClick={() => sposta(i, i - 1)}
                        >
                          <ArrowUp className='size-4' />
                        </Button>
                        <Button
                          variant='ghost'
                          size='icon'
                          className='size-7'
                          disabled={i === ruoli.length - 1}
                          aria-label={t('roles.moveDown', { name: c.nome })}
                          onClick={() => sposta(i, i + 1)}
                        >
                          <ArrowDown className='size-4' />
                        </Button>
                      </div>
                    </TableCell>
                  )}
                </TableRow>
              ))}
              {ruoli.length === 0 && (
                <TableRow>
                  <TableCell
                    colSpan={modificabile ? 5 : 4}
                    className='h-16 text-center text-muted-foreground'
                  >
                    {t('common.loading')}
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </div>
      </Main>
    </>
  )
}

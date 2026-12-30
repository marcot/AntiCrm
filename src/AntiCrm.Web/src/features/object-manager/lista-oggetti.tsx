import { useState } from 'react'
import { Link, useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import { Plus } from 'lucide-react'
import { formatNumero } from '@/lib/format'
import { Badge } from '@/components/ui/badge'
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
import { useOggettiOm } from './api'
import { NuovoOggettoDialog } from './nuovo-oggetto'

/** Elenco di tutti gli oggetti: standard (Azienda, Contatto) e custom, con tipo e conteggi. */
export function ListaOggettiPage() {
  const { t } = useI18n()
  const { data = [], isLoading } = useOggettiOm()
  const [cerca, setCerca] = useState('')
  const [nuovo, setNuovo] = useState(false)
  const navigate = useNavigate()
  const filtrati = data.filter((o) => {
    const q = cerca.trim().toLowerCase()
    return (
      !q ||
      o.nome.toLowerCase().includes(q) ||
      o.plurale.toLowerCase().includes(q) ||
      o.name.includes(q)
    )
  })

  return (
    <>
      <PageHeader />
      <Main className='grid gap-6 [&>*]:min-w-0'>
        <PageTitle
          title={t('objectManager.title')}
          desc={t('objectManager.desc')}
        />
        <div className='flex flex-wrap items-center justify-between gap-3'>
          <Input
            value={cerca}
            onChange={(e) => setCerca(e.target.value)}
            placeholder={t('objectManager.cerca')}
            aria-label={t('objectManager.cerca')}
            className='max-w-sm'
          />
          <Button onClick={() => setNuovo(true)}>
            <Plus />
            {t('objectManager.bottoneNuovoOggetto')}
          </Button>
        </div>
        {nuovo && (
          <NuovoOggettoDialog
            onClose={() => setNuovo(false)}
            onCreato={(name) => {
              setNuovo(false)
              navigate({ to: '/setup/object-manager/$name', params: { name } })
            }}
          />
        )}
        <div className='overflow-x-auto rounded-md border'>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t('objectManager.colNome')}</TableHead>
                <TableHead>{t('objectManager.colDeveloperName')}</TableHead>
                <TableHead>{t('objectManager.colTipo')}</TableHead>
                <TableHead className='text-right'>
                  {t('objectManager.colCampi')}
                </TableHead>
                <TableHead className='text-right'>
                  {t('objectManager.colRecord')}
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {filtrati.map((o) => (
                <TableRow key={o.name}>
                  <TableCell className='font-medium'>
                    <Link
                      to='/setup/object-manager/$name'
                      params={{ name: o.name }}
                      className='text-primary hover:underline'
                    >
                      {o.plurale}
                    </Link>
                    {!o.attivo && (
                      <Badge variant='outline' className='ms-2'>
                        {t('objectManager.disattivo')}
                      </Badge>
                    )}
                  </TableCell>
                  <TableCell className='font-mono text-sm'>{o.name}</TableCell>
                  <TableCell>
                    <Badge
                      variant={o.tipo === 'standard' ? 'outline' : o.sistema ? 'secondary' : 'default'}
                    >
                      {o.sistema
                        ? t('objectManager.tipoSistema')
                        : o.tipo === 'standard'
                          ? t('objectManager.tipoStandard')
                          : t('objectManager.tipoCustom')}
                    </Badge>
                  </TableCell>
                  <TableCell className='text-right tabular-nums'>
                    {formatNumero(o.numeroCampi)}
                  </TableCell>
                  <TableCell className='text-right tabular-nums'>
                    {formatNumero(o.numeroRecord)}
                  </TableCell>
                </TableRow>
              ))}
              {!isLoading && filtrati.length === 0 && (
                <TableRow>
                  <TableCell
                    colSpan={5}
                    className='text-center text-muted-foreground'
                  >
                    {t('objectManager.nessunOggetto')}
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

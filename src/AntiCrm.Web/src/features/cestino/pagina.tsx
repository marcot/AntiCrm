import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { RotateCcw, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { useMe } from '@/stores/auth-store'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { useI18n } from '@/i18n/provider'
import { CestinoConfigurazione } from '@/features/object-manager/cestino'

type VoceRecord = {
  id: number
  tipo: 'azienda' | 'contatto' | 'record-oggetto'
  oggettoId: number | null
  recordId: number
  titolo: string
  contesto: string
  eliminatoIl: string
  eliminatoDa: string
  scadeIl: string
  nContatti: number
  nCorrelati: number
  ripristinabile: boolean
}

const ETICHETTA: Record<VoceRecord['tipo'], string> = {
  azienda: 'cestino.tipoAzienda',
  contatto: 'cestino.tipoContatto',
  'record-oggetto': 'cestino.tipoRecord',
}

/** Cestino per tutti: i record eliminati dall'utente (l'Admin vede tutto) e, solo per l'Admin, la configurazione. */
export function CestinoPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const me = useMe()
  const [daEliminare, setDaEliminare] = useState<VoceRecord | 'tutto' | null>(null)

  const { data: voci = [], isLoading } = useQuery({
    queryKey: ['cestino', 'record'],
    queryFn: async () => (await api.get<VoceRecord[]>('/cestino')).data,
  })

  const ripristina = useMutation({
    mutationFn: async (v: VoceRecord) => api.post(`/cestino/${v.id}/ripristina`),
    onSuccess: () => {
      toast.success(t('objectManager.cestinoRipristinato'))
      // Il record torna in liste, ricerca, report e schede: si ricarica tutto.
      qc.invalidateQueries()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const elimina = useMutation({
    mutationFn: async (v: VoceRecord | 'tutto') => (v === 'tutto' ? api.delete('/cestino') : api.delete(`/cestino/${v.id}`)),
    onSuccess: () => {
      toast.success(t('cestino.eliminato'))
      setDaEliminare(null)
      qc.invalidateQueries({ queryKey: ['cestino', 'record'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <>
      <PageHeader />
      <Main className='grid gap-8 [&>*]:min-w-0'>
        <PageTitle title={t('objectManager.cestino')} desc={t('cestino.desc')} />

        <section className='grid gap-3'>
          <div className='flex items-center justify-between gap-2'>
            <h2 className='text-lg font-semibold'>{t('cestino.record')}</h2>
            {voci.length > 0 && (
              <Button variant='outline' size='sm' onClick={() => setDaEliminare('tutto')}>
                <Trash2 />
                {t('cestino.svuota')}
              </Button>
            )}
          </div>
          <div className='overflow-x-auto rounded-md border'>
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>{t('objectManager.cestinoTipo')}</TableHead>
                  <TableHead>{t('objectManager.cestinoElemento')}</TableHead>
                  <TableHead>{t('objectManager.cestinoContesto')}</TableHead>
                  <TableHead>{t('objectManager.cestinoEliminato')}</TableHead>
                  <TableHead>{t('objectManager.cestinoScade')}</TableHead>
                  <TableHead />
                </TableRow>
              </TableHeader>
              <TableBody>
                {voci.map((v) => (
                  <TableRow key={v.id}>
                    <TableCell>
                      <Badge variant='outline'>{t(ETICHETTA[v.tipo])}</Badge>
                    </TableCell>
                    <TableCell>
                      <span className='font-medium'>{v.titolo}</span>
                      {v.nContatti > 0 && (
                        <span className='text-muted-foreground'> · {t('cestino.contatti', { n: v.nContatti })}</span>
                      )}
                      {v.nCorrelati > 0 && (
                        <span className='text-muted-foreground'> · {t('cestino.correlati', { n: v.nCorrelati })}</span>
                      )}
                    </TableCell>
                    <TableCell>{v.contesto}</TableCell>
                    <TableCell>
                      {formatDataOra(v.eliminatoIl)}
                      <span className='text-muted-foreground'> · {v.eliminatoDa}</span>
                    </TableCell>
                    <TableCell>{formatDataOra(v.scadeIl)}</TableCell>
                    <TableCell className='flex justify-end gap-2'>
                      {v.ripristinabile && (
                        <Button variant='outline' size='sm' disabled={ripristina.isPending} onClick={() => ripristina.mutate(v)}>
                          <RotateCcw />
                          {t('objectManager.cestinoRipristina')}
                        </Button>
                      )}
                      <Button variant='ghost' size='icon' aria-label={t('cestino.eliminaDefinitivamente')} onClick={() => setDaEliminare(v)}>
                        <Trash2 />
                      </Button>
                    </TableCell>
                  </TableRow>
                ))}
                {!isLoading && voci.length === 0 && (
                  <TableRow>
                    <TableCell colSpan={6} className='text-center text-muted-foreground'>{t('objectManager.cestinoVuoto')}</TableCell>
                  </TableRow>
                )}
              </TableBody>
            </Table>
          </div>
          <p className='text-sm text-muted-foreground'>{t('cestino.nota')}</p>
        </section>

        {me?.isAdmin && <CestinoConfigurazione />}

        <ConfirmDialog
          open={daEliminare !== null}
          onOpenChange={(open) => !open && setDaEliminare(null)}
          title={t('cestino.eliminaTitolo')}
          desc={daEliminare === 'tutto' ? t('cestino.svuotaConferma') : t('cestino.eliminaConferma')}
          confirmText={t('cestino.eliminaDefinitivamente')}
          destructive
          isLoading={elimina.isPending}
          handleConfirm={() => daEliminare && elimina.mutate(daEliminare)}
        />
      </Main>
    </>
  )
}

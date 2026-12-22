import { useState } from 'react'
import { AxiosError } from 'axios'
import { useQuery, useQueryClient, useMutation } from '@tanstack/react-query'
import { RotateCcw } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra } from '@/lib/format'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { useI18n } from '@/i18n/provider'

type Tipo =
  | 'oggetto'
  | 'campo-custom'
  | 'campo-oggetto'
  | 'campo-calcolato'
  | 'regola'
  | 'azione'
  | 'vista-oggetto'
  | 'relazione'

type Voce = {
  tipo: Tipo
  id: number
  name: string
  etichetta: string
  eliminatoIl: string
  eliminatoDa: string | null
  scadeIl: string
  contesto: string
  record: number
}

/** Percorso di ripristino per tipo di voce. */
const PERCORSO: Record<Voce['tipo'], string> = {
  oggetto: 'oggetti',
  'campo-custom': 'campi-custom',
  'campo-oggetto': 'campi-oggetto',
  'campo-calcolato': 'campi-calcolati',
  regola: 'regole',
  azione: 'azioni',
  'vista-oggetto': 'viste-oggetto',
  relazione: 'relazioni',
}

/** Etichetta del badge per tipo di voce. */
const ETICHETTA: Record<Tipo, string> = {
  oggetto: 'objectManager.cestinoOggetto',
  'campo-custom': 'objectManager.cestinoCampo',
  'campo-oggetto': 'objectManager.cestinoCampo',
  'campo-calcolato': 'objectManager.cestinoCampoCalcolato',
  regola: 'objectManager.cestinoRegola',
  azione: 'objectManager.cestinoAzione',
  'vista-oggetto': 'objectManager.cestinoVista',
  relazione: 'objectManager.cestinoRelazione',
}

/** Il 409 «nome in uso» del ripristino: si può risolvere scegliendo un altro nome. */
function nomeInUso(e: unknown): boolean {
  return e instanceof AxiosError && e.response?.status === 409 && (e.response.data as { codice?: string } | undefined)?.codice === 'nomeInUso'
}

/** Configurazione eliminata dall'Object Manager (solo Admin), con il ripristino entro 15 giorni. */
export function CestinoConfigurazione() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: voci = [], isLoading } = useQuery({
    queryKey: ['om', 'cestino'],
    queryFn: async () => (await api.get<Voce[]>('/admin/object-manager/cestino')).data,
  })

  // Voce da ripristinare con un nuovo nome, dopo un 409 «nome in uso».
  const [rinomina, setRinomina] = useState<{ voce: Voce; messaggio: string } | null>(null)
  const [nuovoNome, setNuovoNome] = useState('')

  const ripristina = useMutation({
    mutationFn: async ({ voce, nome }: { voce: Voce; nome?: string }) =>
      api.post(`/admin/object-manager/cestino/${PERCORSO[voce.tipo]}/${voce.id}/ripristina`, nome ? { nuovoNome: nome } : {}),
    onSuccess: () => {
      toast.success(t('objectManager.cestinoRipristinato'))
      setRinomina(null)
      // Il ripristino può rimettere in gioco regole, Action, viste e campi in più pagine: si ricarica tutto.
      qc.invalidateQueries()
    },
    onError: (e, { voce }) => {
      if (nomeInUso(e)) {
        setNuovoNome('')
        setRinomina({ voce, messaggio: errorMessage(e) })
      } else toast.error(errorMessage(e))
    },
  })

  return (
    <>
      <div className='grid gap-4 [&>*]:min-w-0'>
        <div>
          <h2 className='text-lg font-semibold'>{t('objectManager.cestinoConfigurazione')}</h2>
          <p className='text-sm text-muted-foreground'>{t('objectManager.cestinoDesc')}</p>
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
                <TableHead className='text-right'>{t('objectManager.cestinoRecord')}</TableHead>
                <TableHead />
              </TableRow>
            </TableHeader>
            <TableBody>
              {voci.map((v) => (
                <TableRow key={`${v.tipo}-${v.id}`}>
                  <TableCell>
                    <Badge variant='outline'>
                      {t(ETICHETTA[v.tipo])}
                    </Badge>
                  </TableCell>
                  <TableCell>
                    <span className='font-medium'>{v.etichetta}</span>{' '}
                    {v.name !== v.etichetta && <span className='font-mono text-xs text-muted-foreground'>({v.name})</span>}
                  </TableCell>
                  <TableCell>{v.contesto}</TableCell>
                  <TableCell>
                    {formatDataOra(v.eliminatoIl)}
                    {v.eliminatoDa && <span className='text-muted-foreground'> · {v.eliminatoDa}</span>}
                  </TableCell>
                  <TableCell>{formatDataOra(v.scadeIl)}</TableCell>
                  <TableCell className='text-right tabular-nums'>{v.record}</TableCell>
                  <TableCell className='text-end'>
                    <Button variant='outline' size='sm' disabled={ripristina.isPending} onClick={() => ripristina.mutate({ voce: v })}>
                      <RotateCcw />
                      {t('objectManager.cestinoRipristina')}
                    </Button>
                  </TableCell>
                </TableRow>
              ))}
              {!isLoading && voci.length === 0 && (
                <TableRow>
                  <TableCell colSpan={7} className='text-center text-muted-foreground'>{t('objectManager.cestinoVuoto')}</TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </div>
        <Dialog open={rinomina !== null} onOpenChange={(open) => !open && setRinomina(null)}>
          <DialogContent>
            <DialogHeader>
              <DialogTitle>{t('objectManager.cestinoNuovoNomeTitolo')}</DialogTitle>
              <DialogDescription>{rinomina?.messaggio}</DialogDescription>
            </DialogHeader>
            <Input
              value={nuovoNome}
              onChange={(e) => setNuovoNome(e.target.value)}
              placeholder={rinomina?.voce.name}
              aria-label={t('objectManager.cestinoNuovoNome')}
              autoFocus
            />
            <DialogFooter>
              <Button variant='outline' onClick={() => setRinomina(null)}>{t('common.cancel')}</Button>
              <Button
                disabled={!nuovoNome.trim() || ripristina.isPending}
                onClick={() => rinomina && ripristina.mutate({ voce: rinomina.voce, nome: nuovoNome.trim() })}
              >
                {t('objectManager.cestinoRipristina')}
              </Button>
            </DialogFooter>
          </DialogContent>
        </Dialog>
      </div>
    </>
  )
}

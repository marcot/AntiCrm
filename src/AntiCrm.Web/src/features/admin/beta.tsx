import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Download, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { GRIGLIA } from '@/components/griglia'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

type Iscritto = { id: number; nome: string; email: string; consensoIl: string; versioneInformativa: string; origine: string }
type Elenco = { totale: number; righe: Iscritto[] }

/** Chi si è iscritto alla beta dal sito pubblico: elenco, esportazione e cancellazione su richiesta dell'interessato. */
export function BetaPage() {
  const qc = useQueryClient()
  const [daCancellare, setDaCancellare] = useState<Iscritto | null>(null)
  const { data } = useQuery({ queryKey: ['admin', 'beta'], queryFn: async () => (await api.get<Elenco>('/admin/beta')).data })
  const elimina = useMutation({
    mutationFn: async (id: number) => api.delete(`/admin/beta/${id}`),
    onSuccess: () => {
      toast.success('Iscrizione cancellata')
      setDaCancellare(null)
      qc.invalidateQueries({ queryKey: ['admin', 'beta'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const righe = data?.righe ?? []
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        <PageTitle
          title='Iscritti beta'
          desc='Chi ha lasciato nome ed email dal sito pubblico, con il consenso dato nel modulo. Cancella una riga se la persona lo chiede.'
        >
          <Button variant='outline' asChild>
            <a href='/api/admin/beta/export' download>
              <Download />
              Esporta CSV
            </a>
          </Button>
        </PageTitle>
        <p className='text-sm text-muted-foreground' aria-live='polite'>
          {data ? `${formatNumero(data.totale)} ${data.totale === 1 ? 'iscritto' : 'iscritti'}` : 'Caricamento…'}
        </p>
        <div className={GRIGLIA.contenitore}>
          <Table className={GRIGLIA.tabella}>
            <TableHeader className={GRIGLIA.intestazione}>
              <TableRow>
                <TableHead scope='col' className='w-[26%]'>Nome</TableHead>
                <TableHead scope='col'>Email</TableHead>
                <TableHead scope='col' className='w-44'>Iscritto il</TableHead>
                <TableHead scope='col' className='w-32'>Informativa</TableHead>
                <TableHead scope='col' className='w-16'>
                  <span className='sr-only'>Azioni</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody className={GRIGLIA.corpo}>
              {righe.map((r) => (
                <TableRow key={r.id} className={GRIGLIA.riga}>
                  <TableCell className={`${GRIGLIA.cella} font-medium`}>{r.nome}</TableCell>
                  <TableCell className={GRIGLIA.cella}>
                    <a className='text-primary hover:underline' href={`mailto:${r.email}`}>
                      {r.email}
                    </a>
                  </TableCell>
                  <TableCell className={`${GRIGLIA.cella} text-sm tabular-nums`}>{formatDataOra(r.consensoIl)}</TableCell>
                  <TableCell className={`${GRIGLIA.cella} text-sm text-muted-foreground`}>versione {r.versioneInformativa}</TableCell>
                  <TableCell className={`${GRIGLIA.cella} text-end @2xl:@max-5xl:col-span-2`}>
                    <Button variant='ghost' size='icon' aria-label={`Cancella ${r.nome}`} onClick={() => setDaCancellare(r)}>
                      <Trash2 />
                    </Button>
                  </TableCell>
                </TableRow>
              ))}
              {data && righe.length === 0 && (
                <TableRow>
                  <TableCell colSpan={5} className='py-10 text-center text-muted-foreground'>
                    Nessuna iscrizione per ora.
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </div>
      </Main>
      <ConfirmDialog
        open={daCancellare !== null}
        onOpenChange={(aperto) => !aperto && setDaCancellare(null)}
        title='Cancellare l’iscrizione?'
        desc={`Nome ed email di ${daCancellare?.nome ?? ''} vengono eliminati dall’elenco. L’operazione non si può annullare.`}
        confirmText='Cancella'
        destructive
        isLoading={elimina.isPending}
        handleConfirm={() => daCancellare && elimina.mutate(daCancellare.id)}
      />
    </>
  )
}

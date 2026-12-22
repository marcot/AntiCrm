import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { useUtenti } from '@/stores/auth-store'
import { Badge } from '@/components/ui/badge'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { etichetteModalita, type Lotto } from './api'
import { LottoDettaglio } from './lotto'
import { ImportErroriInvio } from './errori-invio'
import { ImportInvii } from './invii'
import { ImportWizard } from './wizard'

export function useLotti() {
  return useQuery({ queryKey: ['import', 'lotti'], queryFn: async () => (await api.get<Lotto[]>('/import/lotti')).data })
}

export function ImportPage() {
  const { data: lotti = [] } = useLotti()
  const { nome } = useUtenti()
  return (
    <>
      <PageHeader />
      <Main className='grid gap-6 [&>*]:min-w-0'>
        <PageTitle title='Import' desc="Carica un file, associa le colonne, controlla l'anteprima e applica." />
        <ImportWizard />
        <ImportErroriInvio />
        <ImportInvii />
        <Card>
          <CardHeader>
            <CardTitle>
              <h2>Import recenti</h2>
            </CardTitle>
          </CardHeader>
          <CardContent className='overflow-x-auto'>
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead scope='col'>Lotto</TableHead>
                  <TableHead scope='col'>File</TableHead>
                  <TableHead scope='col'>Chiave e modalità</TableHead>
                  <TableHead scope='col'>Esito</TableHead>
                  <TableHead scope='col'>Utente</TableHead>
                  <TableHead scope='col'>Data</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {lotti.map((l) => (
                  <TableRow key={l.id}>
                    <TableCell>
                      <Link to='/setup/import/$id' params={{ id: String(l.id) }} className='text-primary hover:underline'>
                        #{l.id}
                      </Link>
                    </TableCell>
                    <TableCell>
                      {l.nomeFile}
                      {l.foglio && <span className='text-muted-foreground'> · {l.foglio}</span>}
                    </TableCell>
                    <TableCell className='text-sm'>
                      {l.chiaveCorrispondenza} · {etichetteModalita[l.modalita].titolo}
                    </TableCell>
                    <TableCell className='text-sm'>
                      <Badge variant={l.stato === 'Applicato' ? 'default' : 'outline'} className='me-2'>
                        {l.stato}
                      </Badge>
                      +{formatNumero(l.nuovi)} · ~{formatNumero(l.aggiornati)}
                      {l.errori > 0 && <span className='text-destructive'> · {formatNumero(l.errori)} errori</span>}
                    </TableCell>
                    <TableCell>{nome(l.utenteId)}</TableCell>
                    <TableCell className='whitespace-nowrap'>{formatDataOra(l.applicatoIl ?? l.creatoIl)}</TableCell>
                  </TableRow>
                ))}
                {lotti.length === 0 && (
                  <TableRow>
                    <TableCell colSpan={6} className='text-center text-muted-foreground'>
                      Nessun import.
                    </TableCell>
                  </TableRow>
                )}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      </Main>
    </>
  )
}

export function LottoPage({ id }: { id: number }) {
  const { data: l } = useQuery({ queryKey: ['import', 'lotto', id], queryFn: async () => (await api.get<Lotto>(`/import/${id}`)).data })
  const { nome } = useUtenti()
  return (
    <>
      <PageHeader />
      <Main className='grid gap-4 [&>*]:min-w-0'>
        {l && (
          <>
            <PageTitle
              title={`Import #${l.id}`}
              desc={`${l.nomeFile}${l.foglio ? ` · ${l.foglio}` : ''} · ${l.stato} · ${nome(l.utenteId)} · ${formatDataOra(l.applicatoIl ?? l.creatoIl)}`}
            />
            <LottoDettaglio lotto={l} />
          </>
        )}
      </Main>
    </>
  )
}

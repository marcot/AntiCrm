import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { cn } from '@/lib/utils'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

/* ───────── types ───────── */

type Consenso = {
  id: number
  soggetto: string
  emailNormalizzata: string | null
  concesso: boolean
  registratoIl: string
  revocatoIl: string | null
  finalita: string
  informativa: string
  modulo: string | null
}
type Richiesta = {
  id: number
  email: string
  tipo: string
  stato: string
  createdAt: string
  scadenza: string
}

/* ───────── shared helpers ───────── */

function StatoChip({ stato }: { stato: string }) {
  const cls = cn(
    'inline-flex items-center rounded-sm border px-1.5 py-px text-[0.75rem] font-medium',
    stato === 'Evasa' && 'border-border bg-muted text-muted-foreground',
    stato === 'In attesa' && 'border-amber-400/60 bg-amber-50 text-amber-700 dark:border-amber-600/60 dark:bg-amber-950/40 dark:text-amber-300',
    !['Evasa', 'In attesa'].includes(stato) && 'border-border bg-card text-card-foreground',
  )
  return <span className={cls}>{stato}</span>
}

function RisoltoChip() {
  return (
    <span className="inline-flex items-center rounded-sm border border-border bg-emerald-50 px-1.5 py-px text-[0.75rem] font-medium text-emerald-700 dark:border-emerald-700/50 dark:bg-emerald-950/40 dark:text-emerald-300">
      Risolto
    </span>
  )
}

function NegatoChip() {
  return (
    <span className="inline-flex items-center rounded-sm border border-border bg-destructive/10 px-1.5 py-px text-[0.75rem] font-medium text-destructive">
      Negato
    </span>
  )
}

function ConcessoChip() {
  return (
    <span className="inline-flex items-center rounded-sm border border-border bg-emerald-50 px-1.5 py-px text-[0.75rem] font-medium text-emerald-700 dark:border-emerald-700/50 dark:bg-emerald-950/40 dark:text-emerald-300">
      Concesso
    </span>
  )
}

/* ───────── page ───────── */

export function ConsensiAdminPage() {
  const qc = useQueryClient()
  const consensi = useQuery({ queryKey: ['admin', 'sales', 'consensi'], queryFn: async () => (await api.get<Consenso[]>('/admin/sales/consensi')).data })
  const richieste = useQuery({ queryKey: ['admin', 'sales', 'richieste'], queryFn: async () => (await api.get<Richiesta[]>('/admin/sales/richieste-interessati')).data })
  const evadi = useMutation({ mutationFn: async (id: number) => api.post(`/admin/sales/richieste-interessati/${id}/evadi`), onSuccess: () => { toast.success('Richiesta marcata come evasa'); qc.invalidateQueries({ queryKey: ['admin', 'sales', 'richieste'] }) }, onError: (e) => toast.error(errorMessage(e)) })
  return (
    <>
      <PageHeader />
      <Main className="grid gap-6">
        <PageTitle title="Consensi" desc="Prove di consenso e richieste GDPR. Il testo legale dell'informativa va configurato con il titolare del trattamento." />

        <ConsensoEsecutivo consensi={consensi.data ?? []} richieste={richieste.data ?? []} evadi={evadi.mutate} evadiLoading={evadi.isPending} />
      </Main>
    </>
  )
}

/* ───────── esecuzione panel ───────── */

function ConsensoEsecutivo({ consensi, richieste, evadi, evadiLoading }: {
  consensi: Consenso[]
  richieste: Richiesta[]
  evadi: (id: number) => void
  evadiLoading: boolean
}) {
  return (
    <div className="grid gap-6">
      {/* consensi recenti */}
      <div className="rounded-lg border border-border bg-card">
        <div className="border-b border-border px-5 py-3">
          <h2 className="text-[0.925rem] font-semibold leading-tight tracking-tight">Consensi recenti</h2>
        </div>
        <div className="overflow-auto">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Soggetto</TableHead>
                <TableHead>Esito</TableHead>
                <TableHead>Revoca</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {consensi.map((c) => (
                <TableRow key={c.id}>
                  <TableCell>
                    <div className="truncate font-medium">{c.emailNormalizzata || c.soggetto}</div>
                    <div className="mt-0.5 text-xs text-muted-foreground">{c.finalita} · {c.informativa}</div>
                  </TableCell>
                  <TableCell>{c.concesso ? <ConcessoChip /> : <NegatoChip />}</TableCell>
                  <TableCell>{c.revocatoIl ? 'Revocato' : '—'}</TableCell>
                </TableRow>
              ))}
              {consensi.length === 0 && (
                <TableRow><TableCell colSpan={3} className="text-center py-10 text-sm text-muted-foreground">Nessun consenso registrato.</TableCell></TableRow>
              )}
            </TableBody>
          </Table>
        </div>
      </div>

      {/* richieste */}
      <div className="rounded-lg border border-border bg-card">
        <div className="flex items-center justify-between border-b border-border px-5 py-3">
          <div>
            <h2 className="text-[0.925rem] font-semibold leading-tight tracking-tight">Richieste degli interessati</h2>
            <p className="mt-0.5 text-xs text-muted-foreground">Diritto di accesso, rettifica, cancellazione e portabilità</p>
          </div>
          <span className="text-xs text-muted-foreground">
            {richieste.filter(r => r.stato !== 'Evasa').length} in attesa
          </span>
        </div>
        <div className="overflow-auto">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Email</TableHead>
                <TableHead>Tipo</TableHead>
                <TableHead>Stato</TableHead>
                <TableHead className="w-[7rem]">Scadenza</TableHead>
                <TableHead className="w-[7rem]" />
              </TableRow>
            </TableHeader>
            <TableBody>
              {richieste.map((r) => (
                <TableRow key={r.id}>
                  <TableCell className="font-mono text-xs">{r.email}</TableCell>
                  <TableCell>{r.tipo}</TableCell>
                  <TableCell>{r.stato === 'Evasa' ? <RisoltoChip /> : <StatoChip stato={r.stato} />}</TableCell>
                  <TableCell className="text-xs">{new Date(r.scadenza).toLocaleDateString('it-IT')}</TableCell>
                  <TableCell className="text-right">
                    {r.stato !== 'Evasa' && (
                      <Button size="sm" variant="outline" onClick={() => evadi(r.id)} disabled={evadiLoading}>
                        Evadi
                      </Button>
                    )}
                  </TableCell>
                </TableRow>
              ))}
              {richieste.length === 0 && (
                <TableRow><TableCell colSpan={5} className="text-center py-10 text-sm text-muted-foreground">Nessuna richiesta.</TableCell></TableRow>
              )}
            </TableBody>
          </Table>
        </div>
      </div>
    </div>
  )
}

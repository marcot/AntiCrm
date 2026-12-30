import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { cn } from '@/lib/utils'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

/* ───────── types ───────── */

type RegolaScoring = {
  id: number
  nome: string
  campo: string
  operatore: string
  valore: string | null
  punti: number
  attiva: boolean
}

/* ───────── page ───────── */

export function LeadAdminPage() {
  return (
    <>
      <PageHeader />
      <Main className="grid gap-6">
        <PageTitle title="Lead Scoring" desc="Regole di scoring per l'acquisizione e la qualificazione dei lead." />
        <ScoringPanel />
      </Main>
    </>
  )
}

/* ───────── scoring panel ───────── */

function ScoringPanel() {
  const qc = useQueryClient()
  const { data = [] } = useQuery({ queryKey: ['admin', 'sales', 'scoring'], queryFn: async () => (await api.get<RegolaScoring[]>('/admin/sales/regole-scoring')).data })
  const [nome, setNome] = useState('')
  const [campo, setCampo] = useState('email')
  const [operatore, setOperatore] = useState('exists')
  const [valore, setValore] = useState('')
  const [punti, setPunti] = useState('10')
  const [formOpen, setFormOpen] = useState(false)
  const crea = useMutation({ mutationFn: async () => api.post('/admin/sales/regole-scoring', { nome, campo, operatore, valore: valore || null, punti: Number(punti), attiva: true }), onSuccess: () => { toast.success('Regola aggiunta'); setNome(''); setFormOpen(false); qc.invalidateQueries({ queryKey: ['admin', 'sales', 'scoring'] }) }, onError: (e) => toast.error(errorMessage(e)) })

  return (
    <div className="rounded-lg border border-border bg-card">
      <div className="flex items-center justify-between border-b border-border px-5 py-3">
        <div>
          <h2 className="text-[0.925rem] font-semibold leading-tight tracking-tight">Regole di scoring</h2>
          <p className="mt-0.5 text-xs text-muted-foreground">Assegna punti ai lead in base a campo e condizione</p>
        </div>
        <Button size="sm" variant="outline" onClick={() => setFormOpen(!formOpen)}>
          {formOpen ? 'Annulla' : 'Nuova regola'}
        </Button>
      </div>

      {formOpen && (
        <div className="border-b border-border bg-muted/30 px-5 py-5">
          <div className="grid gap-4">
            <div className="grid gap-2 sm:grid-cols-2">
              <div className="grid gap-1.5">
                <label className="text-xs font-medium leading-5 text-muted-foreground" htmlFor="sc-nome">Nome regola</label>
                <Input id="sc-nome" placeholder="es. Email verificata" value={nome} onChange={(e) => setNome(e.target.value)} className="h-9" />
              </div>
              <div className="grid gap-1.5">
                <label className="text-xs font-medium leading-5 text-muted-foreground" htmlFor="sc-punti">Punti</label>
                <Input id="sc-punti" type="number" placeholder="10" value={punti} onChange={(e) => setPunti(e.target.value)} className="h-9" />
              </div>
            </div>
            <div className="grid gap-2 sm:grid-cols-3">
              <div className="grid gap-1.5">
                <label className="text-xs font-medium leading-5 text-muted-foreground" htmlFor="sc-campo">Campo</label>
                <Input id="sc-campo" placeholder="email, azienda, custom.x" value={campo} onChange={(e) => setCampo(e.target.value)} className="h-9" />
              </div>
              <div className="grid gap-1.5">
                <label className="text-xs font-medium leading-5 text-muted-foreground" htmlFor="sc-operatore">Operatore</label>
                <select id="sc-operatore" className="h-9 rounded-md border border-border bg-background px-2.5 text-sm" value={operatore} onChange={(e) => setOperatore(e.target.value)}>
                  <option value="exists">Esiste</option>
                  <option value="notexists">Non esiste</option>
                  <option value="contains">Contiene</option>
                  <option value="equals">Uguale</option>
                  <option value="not-equals">Diverso</option>
                </select>
              </div>
              <div className="grid gap-1.5">
                <label className="text-xs font-medium leading-5 text-muted-foreground" htmlFor="sc-valore">Valore</label>
                <Input id="sc-valore" placeholder="—" value={valore} onChange={(e) => setValore(e.target.value)} className="h-9" />
              </div>
            </div>
            <div className="flex justify-end">
              <Button size="sm" disabled={crea.isPending || !nome.trim() || !campo.trim()}>
                {crea.isPending ? 'Aggiunta…' : 'Aggiungi regola'}
              </Button>
            </div>
          </div>
        </div>
      )}

      <div className="overflow-auto">
        {data.length === 0
          ? <div className="px-5 py-10 text-center text-sm text-muted-foreground">Nessuna regola configurata.</div>
          : (
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Nome</TableHead>
                  <TableHead>Condizione</TableHead>
                  <TableHead className="w-[5rem] text-right">Punti</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {data.map((r) => (
                  <TableRow key={r.id}>
                    <TableCell className="font-medium">{r.nome}</TableCell>
                    <TableCell className="font-mono text-xs">
                      {r.campo} <span className="text-muted-foreground">{r.operatore}</span>{r.valore ? <span className="text-foreground"> {r.valore}</span> : <span className="text-muted-foreground"> (esiste)</span>}
                    </TableCell>
                    <TableCell className="text-right">
                      <span className={cn(
                        'font-mono text-sm font-semibold',
                        r.punti > 0 ? 'text-emerald-600 dark:text-emerald-400' : 'text-destructive',
                      )}>
                        {r.punti > 0 ? '+' : ''}{r.punti}
                      </span>
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          )}
      </div>
    </div>
  )
}

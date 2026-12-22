import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

/* ───────── types ───────── */

type Finalita = {
  codice: string
  nome: string
  descrizione: string
  conservazioneGiorni: number
  richiedeDoubleOptIn: boolean
  attiva: boolean
}

/* ───────── page ───────── */

export function ConservazioneAdminPage() {
  return (
    <>
      <PageHeader />
      <Main className="grid gap-6">
        <PageTitle title="Conservazione" desc="Giorni di conservazione e requisiti di double opt-in per ogni finalità." />
        <RetentionPanel />
      </Main>
    </>
  )
}

/* ───────── retention panel ───────── */

function RetentionPanel() {
  const qc = useQueryClient()
  const { data: finalita = [] } = useQuery({ queryKey: ['admin', 'sales', 'finalita'], queryFn: async () => (await api.get<Finalita[]>('/admin/sales/finalita')).data })
  const salvaFinalita = useMutation({ mutationFn: async (value: Pick<Finalita, 'codice' | 'conservazioneGiorni' | 'richiedeDoubleOptIn' | 'attiva'>) => api.put(`/admin/sales/finalita/${value.codice}`, value), onSuccess: () => { toast.success('Finalità aggiornata'); qc.invalidateQueries({ queryKey: ['admin', 'sales', 'finalita'] }) }, onError: (e) => toast.error(errorMessage(e)) })
  const retention = useMutation({ mutationFn: async () => (await api.post<{ leadAnonimizzati: number; consensiAnonimizzati: number }>('/admin/sales/retention/run')).data, onSuccess: (r) => toast.success(`Retention completata: ${r.leadAnonimizzati} lead e ${r.consensiAnonimizzati} consensi anonimizzati`), onError: (e) => toast.error(errorMessage(e)) })

  return (
    <div className="rounded-lg border border-border bg-card">
      <div className="flex items-center justify-between border-b border-border px-5 py-3">
        <div>
          <h2 className="text-[0.925rem] font-semibold leading-tight tracking-tight">Conservazione e double opt-in</h2>
          <p className="mt-0.5 text-xs text-muted-foreground">Giorni di conservazione e requisiti di conferma per ogni finalità</p>
        </div>
        <Button size="sm" variant="outline" onClick={() => retention.mutate()} disabled={retention.isPending}>
          Esegui retention
        </Button>
      </div>
      <div className="overflow-auto">
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Finalità</TableHead>
              <TableHead className="w-[7rem]">Giorni</TableHead>
              <TableHead className="w-[7rem]">Double opt-in</TableHead>
              <TableHead className="w-[7rem]" />
            </TableRow>
          </TableHeader>
          <TableBody>
            {finalita.map((f) => (
              <FinalitaRow key={f.codice} finalita={f} onSave={salvaFinalita.mutate} saving={salvaFinalita.isPending} />
            ))}
          </TableBody>
        </Table>
        {finalita.length === 0 && <div className="px-5 py-10 text-center text-sm text-muted-foreground">Nessuna finalità configurata.</div>}
      </div>
      <div className="border-t border-border px-5 py-3">
        <p className="text-xs leading-relaxed text-muted-foreground">
          Il valore <code className="rounded bg-muted px-1 py-px text-[0.7rem] font-medium">0</code> disabilita la cancellazione automatica. Definire i tempi con il titolare del trattamento.
        </p>
      </div>
    </div>
  )
}

/* ───────── row helpers ───────── */

function FinalitaRow({ finalita, onSave, saving }: {
  finalita: Finalita
  onSave: (value: Pick<Finalita, 'codice' | 'conservazioneGiorni' | 'richiedeDoubleOptIn' | 'attiva'>) => void
  saving: boolean
}) {
  const [giorni, setGiorni] = useState(finalita.conservazioneGiorni)
  const [doubleOptIn, setDoubleOptIn] = useState(finalita.richiedeDoubleOptIn)
  const hasChanges = giorni !== finalita.conservazioneGiorni || doubleOptIn !== finalita.richiedeDoubleOptIn

  return (
    <TableRow>
      <TableCell>
        <div className="font-medium">{finalita.nome}</div>
        <div className="mt-0.5 text-xs text-muted-foreground">{finalita.codice}</div>
      </TableCell>
      <TableCell>
        <Input className="h-9 w-24" type="number" min={0} max={36500} value={giorni} onChange={(e) => setGiorni(Number(e.target.value))} aria-label={`Giorni ${finalita.nome}`} />
      </TableCell>
      <TableCell>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={doubleOptIn} onChange={(e) => setDoubleOptIn(e.target.checked)} className="h-4 w-4 rounded border-border" />
          Richiesto
        </label>
      </TableCell>
      <TableCell className="text-right">
        <Button size="sm" variant="outline" disabled={!hasChanges || saving} onClick={() => onSave({ codice: finalita.codice, conservazioneGiorni: giorni, richiedeDoubleOptIn: doubleOptIn, attiva: finalita.attiva })}>
          {saving ? 'Salvataggio…' : 'Salva'}
        </Button>
      </TableCell>
    </TableRow>
  )
}

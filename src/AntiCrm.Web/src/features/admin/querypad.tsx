import { useRef, useState, type KeyboardEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Braces, Download, Play, Search } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { ScrollArea } from '@/components/ui/scroll-area'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Textarea } from '@/components/ui/textarea'

type Tabella = { nome: string; colonne: { nome: string; tipo: string }[] }
type Risultato = { colonne: string[]; righe: (string | number | null)[][]; durataMs: number; troncato: boolean }

/** Tabelle di sistema da non mostrare nello schema: Identity (AspNet*) e migrazioni EF (__*). */
const tabellaDiSistema = /^(aspnet|__)/i
const esempio = `SELECT a.RagioneSociale AS azienda, count(c.Id) AS contatti\nFROM Aziende AS a\nLEFT JOIN Contatti AS c ON c.AziendaId = a.Id\nGROUP BY a.Id, a.RagioneSociale\nORDER BY contatti DESC\nLIMIT 50;`

function scaricaCsv(result: Risultato) {
  const cell = (v: string | number | null) => {
    if (v === null) return ''
    if (typeof v === 'number') return String(v)
    const safe = /^[=+\-@\t\r]/.test(v) ? `'${v}` : v
    return `"${safe.replace(/"/g, '""')}"`
  }
  const csv = [result.colonne.map(cell), ...result.righe.map((r) => r.map(cell))]
    .map((r) => r.join(','))
    .join('\r\n')
  const a = document.createElement('a')
  a.href = URL.createObjectURL(new Blob(['\ufeff', csv], { type: 'text/csv;charset=utf-8' }))
  a.download = 'querypad.csv'
  a.click()
  setTimeout(() => URL.revokeObjectURL(a.href), 1_000)
}

export function QuerypadPage() {
  const [sql, setSql] = useState(esempio)
  const [ricerca, setRicerca] = useState('')
  const [result, setResult] = useState<Risultato | null>(null)
  const [errore, setErrore] = useState('')
  const [busy, setBusy] = useState(false)
  const editor = useRef<HTMLTextAreaElement>(null)
  const { data: schema = [] } = useQuery({
    queryKey: ['querypad-schema'],
    queryFn: async () => (await api.get<Tabella[]>('/admin/querypad/schema')).data,
  })
  const visibili = schema
    .filter((t) => !tabellaDiSistema.test(t.nome))
    .filter((t) =>
      `${t.nome} ${t.colonne.map((c) => c.nome).join(' ')}`.toLowerCase().includes(ricerca.toLowerCase())
    )

  const inserisci = (text: string) => {
    const area = editor.current
    if (!area) return
    const { selectionStart: start, selectionEnd: end } = area
    setSql((old) => old.slice(0, start) + text + old.slice(end))
    requestAnimationFrame(() => {
      area.focus()
      area.setSelectionRange(start + text.length, start + text.length)
    })
  }
  const esegui = async () => {
    setBusy(true)
    setErrore('')
    setResult(null)
    try {
      const response = (await api.post<Risultato>('/admin/querypad/esegui', { sql })).data
      setResult(response)
    } catch (e) {
      setErrore(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }
  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if ((event.metaKey || event.ctrlKey) && event.key === 'Enter') {
      event.preventDefault()
      if (!busy) void esegui()
    }
  }

  return (
    <>
      <PageHeader />
      <Main className='grid gap-5 [&>*]:min-w-0'>
        <PageTitle title='Query rapide' desc='Scrivi una SELECT SQLite e consulta subito i risultati. Le query non cambiano i dati e non diventano report condivisi.' />
        <div className='grid gap-5 xl:grid-cols-[minmax(0,1fr)_18rem]'>
          <section className='grid min-w-0 content-start gap-3' aria-label='Editor SQL'>
            <div className='flex flex-wrap items-center justify-between gap-3'>
              <Label htmlFor='querypad-sql'>SQL</Label>
              <span className='text-xs text-muted-foreground'>⌘/Ctrl + Invio per eseguire</span>
            </div>
            <Textarea
              id='querypad-sql'
              ref={editor}
              value={sql}
              onChange={(e) => setSql(e.target.value)}
              onKeyDown={onKeyDown}
              spellCheck={false}
              className='min-h-48 resize-y font-mono text-sm leading-relaxed'
              aria-describedby='querypad-help'
            />
            <div className='flex flex-wrap items-center justify-between gap-3'>
              <span id='querypad-help' className='text-xs text-muted-foreground'>Una query alla volta · fino a 500 righe · 15 secondi</span>
              <Button onClick={() => void esegui()} disabled={busy || !sql.trim()}>
                <Play aria-hidden='true' /> {busy ? 'Esecuzione…' : 'Esegui SELECT'}
              </Button>
            </div>
          </section>
          <aside className='grid min-w-0 content-start gap-3' aria-label='Schema del database'>
            <div className='flex items-center gap-2 text-sm font-semibold'><Braces className='size-4' aria-hidden='true' /> Schema SQLite</div>
            <div className='relative'>
              <Search className='absolute top-2.5 left-2.5 size-4 text-muted-foreground' aria-hidden='true' />
              <Input aria-label='Cerca tabella o colonna' placeholder='Cerca tabella o colonna' value={ricerca} onChange={(e) => setRicerca(e.target.value)} className='ps-8' />
            </div>
            <ScrollArea className='h-64 rounded-md border xl:h-72'>
              {visibili.map((table) => (
                <details key={table.nome} className='border-b last:border-b-0' open={ricerca.length > 0 || undefined}>
                  <summary className='cursor-pointer px-3 py-2 font-mono text-xs font-semibold hover:bg-muted'>{table.nome}</summary>
                  <div className='pb-2'>
                    {table.colonne.map((column) => (
                      <button
                        type='button'
                        key={column.nome}
                        onClick={() => { inserisci(`"${table.nome.replace(/"/g, '""')}"."${column.nome.replace(/"/g, '""')}"`); toast.success('Colonna inserita') }}
                        title={`Inserisci ${table.nome}.${column.nome}`}
                        className='flex w-full items-center justify-between gap-2 px-4 py-1 text-start text-xs hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring'
                      >
                        <span className='truncate font-mono'>{column.nome}</span><span className='shrink-0 text-muted-foreground'>{column.tipo}</span>
                      </button>
                    ))}
                  </div>
                </details>
              ))}
              {visibili.length === 0 && <p className='p-3 text-sm text-muted-foreground'>Nessuna tabella trovata.</p>}
            </ScrollArea>
            <p className='text-xs text-muted-foreground'>Seleziona una colonna per inserirne il nome nell'editor. Per i campi custom usa <code>json_extract</code>. Le tabelle di sistema (AspNet*, __*) sono nascoste.</p>
          </aside>
        </div>
        {errore && <p role='alert' className='rounded-md border border-destructive/30 p-3 text-sm text-destructive'>{errore}</p>}
        {result && (
          <section aria-label='Risultati della query' className='grid gap-3'>
            <div className='flex flex-wrap items-center justify-between gap-2'>
              <div>
                <h2 className='font-semibold'>Risultati</h2>
                <p className='text-sm text-muted-foreground'>{result.righe.length} righe · {result.durataMs} ms{result.troncato ? ' · Mostrate solo le prime 500 righe' : ''}</p>
              </div>
              <Button variant='outline' size='sm' onClick={() => scaricaCsv(result)} disabled={!result.righe.length}>
                <Download aria-hidden='true' /> Esporta righe visibili
              </Button>
            </div>
            <div className='max-h-[60vh] overflow-auto rounded-md border'>
              <Table>
                <TableHeader><TableRow>{result.colonne.map((name, index) => <TableHead scope='col' key={index} className='whitespace-nowrap'>{name || `Colonna ${index + 1}`}</TableHead>)}</TableRow></TableHeader>
                <TableBody>
                  {result.righe.map((row, i) => <TableRow key={i}>{row.map((v, j) => <TableCell key={j} className='max-w-96 truncate whitespace-nowrap font-mono text-xs tabular-nums' title={v === null ? 'NULL' : String(v)}>{v === null ? <span className='text-muted-foreground'>NULL</span> : String(v)}</TableCell>)}</TableRow>)}
                  {result.righe.length === 0 && <TableRow><TableCell colSpan={Math.max(1, result.colonne.length)} className='py-8 text-center text-muted-foreground'>Nessuna riga corrisponde alla query.</TableCell></TableRow>}
                </TableBody>
              </Table>
            </div>
          </section>
        )}
      </Main>
    </>
  )
}

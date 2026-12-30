import { lazy, Suspense, useState, type ReactNode } from 'react'
import { useI18n } from '@/i18n/provider'
import { ChartColumn, Table2 } from 'lucide-react'
import { errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import {
  Tooltip as UiTooltip,
  TooltipContent,
  TooltipTrigger,
} from '@/components/ui/tooltip'
import { Skeleton } from '@/components/ui/skeleton'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { WidgetCruscotto } from '@/features/cruscotto'
import {
  indiceOrdinamento,
  useAnteprima,
  type Componente,
  type DatoComponente,
  type Risultato,
  widgetPredefiniti,
} from './api'
import {
  etichettaMisura,
  formattaDimensione,
  formattaValore,
  MAX_CATEGORIE,
} from './grafico-formato'
import { TestoMarkdown } from './testo-markdown'

// recharts pesa ~450 KB: si scarica solo quando una card mostra davvero un grafico (non per tabelle, KPI o la Home).
const GraficoRecharts = lazy(() =>
  import('./grafico-recharts').then((m) => ({ default: m.GraficoRecharts }))
)

function Kpi({ r }: { r: Risultato }) {
  const riga = r.righe[0] ?? {}
  return (
    <dl className='grid gap-4 sm:grid-cols-[repeat(auto-fit,minmax(8rem,1fr))]'>
      {r.misureLabel.map((label, i) => (
        <div key={i} className='grid min-w-0 gap-1'>
          <dt className='text-sm text-muted-foreground'>
            {etichettaMisura(label)}
          </dt>
          <dd className='text-2xl font-semibold [overflow-wrap:anywhere] tabular-nums'>
            {formattaValore(riga[`m${i}`])}
          </dd>
        </div>
      ))}
    </dl>
  )
}

function Tabella({ r }: { r: Risultato }) {
  if (r.dimensioniLabel.length === 0) return <Kpi r={r} />
  return (
    <div className='max-h-80 overflow-auto'>
      <Table>
        <TableHeader>
          <TableRow>
            {r.dimensioniLabel.map((l, i) => (
              <TableHead key={`d${i}`} scope='col'>
                {l}
              </TableHead>
            ))}
            {r.misureLabel.map((l, i) => (
              <TableHead key={i} scope='col' className='text-end'>
                {etichettaMisura(l)}
              </TableHead>
            ))}
          </TableRow>
        </TableHeader>
        <TableBody>
          {r.righe.map((riga, i) => (
            <TableRow key={i}>
              {r.dimensioniLabel.map((_, d) => (
                <TableCell
                  key={`d${d}`}
                  className={cn(
                    riga[`d${d}`] == null && 'text-muted-foreground'
                  )}
                >
                  {formattaDimensione(riga[`d${d}`])}
                </TableCell>
              ))}
              {r.misureLabel.map((_, j) => (
                <TableCell key={j} className='text-end tabular-nums'>
                  {formattaValore(riga[`m${j}`])}
                </TableCell>
              ))}
            </TableRow>
          ))}
          {r.righe.length === 0 && (
            <TableRow>
              <TableCell
                colSpan={r.misureLabel.length + 1}
                className='text-center text-muted-foreground'
              >
                Nessun dato.
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
    </div>
  )
}

export function Visualizzazione({
  dato,
  comeTabella,
}: {
  dato: DatoComponente
  comeTabella: boolean
}) {
  const { componente: c, risultato: r, errore } = dato
  if (c.widget === 'testo') return <TestoMarkdown testo={c.testo ?? ''} />
  if (c.widget) return <WidgetCruscotto tipo={c.widget} />
  if (errore) return <p className='text-sm text-destructive'>{errore}</p>
  if (!r) return <Skeleton className='h-40 w-full' />
  // Senza dimensione ci sono solo KPI complessivi: nessun grafico ha senso.
  if (r.dimensioniLabel.length === 0) return <Kpi r={r} />
  if (comeTabella || c.viz === 'griglia') return <Tabella r={r} />
  if (r.righe.length === 0)
    return <p className='text-sm text-muted-foreground'>Nessun dato.</p>
  const gruppiDescrizione =
    c.viz === 'barre-stacked' && r.dimensioniLabel.length > 1
      ? `${r.dimensioniLabel[0]} con serie ${r.dimensioniLabel[1]}`
      : r.dimensioniLabel.join(', ')
  const descrizione =
    `${c.titolo ?? ''} ${r.misureLabel.map(etichettaMisura).join(', ')} per ${gruppiDescrizione}`.trim()
  return (
    <>
      <div
        role='img'
        aria-label={`Grafico: ${descrizione}. Usa «Tabella» per i valori.`}
      >
        <Suspense fallback={<Skeleton className='h-60 w-full' />}>
          <GraficoRecharts
            r={r}
            viz={c.viz}
            ordinePer={indiceOrdinamento(c)}
            sommabile={
              c.misure[0]?.funzione === 'count' ||
              c.misure[0]?.funzione === 'sum'
            }
          />
        </Suspense>
      </div>
      {r.righe.length > MAX_CATEGORIE &&
        c.viz !== 'torta' &&
        c.viz !== 'barre-stacked' && (
          <p className='mt-1 text-xs text-muted-foreground'>
            Mostrate le prime {MAX_CATEGORIE} categorie su {r.righe.length}: usa
            «Tabella» per vederle tutte.
          </p>
        )}
      {c.viz === 'barre-stacked' && (
        <p className='mt-1 text-xs text-muted-foreground'>
          Il grafico mostra fino a {MAX_CATEGORIE} gruppi principali; se
          necessario, le serie oltre le prime 3 sono raccolte in «Altri».
        </p>
      )}
    </>
  )
}

/** Card di un componente con titolo, interruttore grafico/tabella e uno spazio per le azioni (modifica, rimuovi…). */
export function ComponenteCard({
  dato,
  azioni,
  barra,
  className,
}: {
  dato: DatoComponente
  /** Pulsanti accanto al titolo (es. «mostra in home»). */
  azioni?: ReactNode
  /** Barra di strumenti su una riga propria sotto il titolo (modifica del layout): non schiaccia il titolo. */
  barra?: ReactNode
  /** className aggiuntiva per il <section> del componente. */
  className?: string
}) {
  const { t } = useI18n()
  const [tabella, setTabella] = useState(false)
  const c = dato.componente
  const grafico =
    c.viz !== 'griglia' && (dato.risultato?.dimensioniLabel.length ?? 0) > 0
  // I componenti predefiniti della Home di sistema nascono con il titolo in italiano: finché non lo si rinomina, si traduce.
  const predefinito = widgetPredefiniti.find((w) => w.tipo === c.widget)
  const titolo =
    predefinito && c.titolo === predefinito.label
      ? t(`dashboard.widget.${predefinito.tipo}`)
      : c.titolo
  // La striscia dei numeri chiave occupa tutta la larghezza del riquadro: niente margine interno.
  const senzaMargine = c.widget === 'kpi'
  const testo = c.widget === 'testo'
  // Un testo senza riquadro sta direttamente sulla pagina (es. il titolo della Dashboard). In modifica la barra resta
  // raggiungibile, con un contorno tratteggiato che dice dove finisce il blocco.
  if (testo && c.senzaRiquadro)
    return (
      <section
        className={cn(
          'min-w-0',
          barra && 'rounded-lg border border-dashed border-border'
        )}
        aria-label={titolo || undefined}
      >
        {barra && (
          <div className='flex flex-wrap items-center gap-0.5 border-b border-dashed border-border px-4 py-1.5'>
            {barra}
          </div>
        )}
        <div className={cn('grid gap-3', barra && 'p-5')}>
          {titolo && (
            <h2 className='text-2xl leading-tight font-semibold tracking-tight text-balance'>
              {titolo}
            </h2>
          )}
          <Visualizzazione dato={dato} comeTabella={false} />
        </div>
        {azioni && <div className='mt-1 flex justify-end'>{azioni}</div>}
      </section>
    )
  return (
    <section
      className={cn(
        'min-w-0 overflow-hidden rounded-lg border border-border bg-card',
        className
      )}
    >
      <div
        className={cn(
          'flex items-center justify-between gap-3 border-b border-border bg-table-header px-5 py-3.5',
          testo && !titolo && !azioni && 'hidden'
        )}
      >
        {/* Il titolo può essere troncato: il tooltip mostra il testo completo, anche da tastiera. */}
        <UiTooltip>
          <TooltipTrigger asChild>
            <h2 tabIndex={0} className='min-w-0 truncate font-semibold'>
              {titolo || (testo ? '' : t('dashboard.untitled'))}
            </h2>
          </TooltipTrigger>
          <TooltipContent>
            {titolo || (testo ? '' : t('dashboard.untitled'))}
          </TooltipContent>
        </UiTooltip>
        <div className='flex shrink-0 items-center gap-1'>
          {grafico && (
            <Button
              variant='ghost'
              size='sm'
              onClick={() => setTabella((v) => !v)}
              aria-pressed={tabella}
            >
              {tabella ? <ChartColumn /> : <Table2 />}
              {tabella ? t('dashboard.showChart') : t('dashboard.showTable')}
            </Button>
          )}
          {azioni}
        </div>
      </div>
      {barra && (
        <div className='flex flex-wrap items-center gap-0.5 border-b border-border px-4 py-1.5'>
          {barra}
        </div>
      )}
      <div className={senzaMargine ? '' : 'p-5'}>
        <Visualizzazione dato={dato} comeTabella={tabella} />
      </div>
    </section>
  )
}

/** Come ComponenteCard, ma esegue lui l'anteprima della spec (editor e modifica del layout, dove i dati non sono salvati). */
export function ComponenteCardLive({
  componente,
  azioni,
  barra,
  className,
}: {
  componente: Componente
  azioni?: ReactNode
  barra?: ReactNode
  className?: string
}) {
  const q = useAnteprima(componente, true)
  const dato: DatoComponente = {
    componente,
    risultato: q.data ?? null,
    errore: q.error ? errorMessage(q.error) : null,
  }
  return (
    <ComponenteCard
      dato={dato}
      azioni={azioni}
      barra={barra}
      className={className}
    />
  )
}

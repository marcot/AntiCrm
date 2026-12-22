import { useMemo, type ReactNode } from 'react'
import {
  Bar,
  BarChart,
  CartesianGrid,
  Cell,
  Legend,
  Line,
  LineChart,
  Pie,
  PieChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts'
import type { Risultato, Viz } from './api'
import {
  COLORE_ALTRI,
  COLORI,
  etichettaMisura,
  MAX_CATEGORIE,
  nomeGruppo,
  numero,
} from './grafico-formato'
import { datiStacked } from './grafico-stacked'

/** Per gli assi: 1.500.000 → «1,5 Mln», così le etichette non vengono tagliate. */
const compatto = new Intl.NumberFormat('it-IT', {
  notation: 'compact',
  maximumFractionDigits: 1,
})

type Punto = { nome: string; valore: number | null }

/** Punti di una sola misura: ogni misura ha il suo grafico (la scala è una sola per asse). */
function perMisura(r: Risultato, i: number): Punto[] {
  return r.righe.slice(0, MAX_CATEGORIE).map((riga) => ({
    nome: nomeGruppo(riga, r.dimensioniLabel.length),
    valore: (riga[`m${i}`] as number | null) ?? null,
  }))
}

const stileTooltip = {
  background: 'var(--popover)',
  color: 'var(--popover-foreground)',
  border: '1px solid var(--border)',
  borderRadius: 8,
  fontSize: 12,
}
const tick = { fill: 'var(--muted-foreground)', fontSize: 12 }

function assi(punti: ReadonlyArray<{ nome: string }>) {
  return (
    <>
      <CartesianGrid vertical={false} stroke='var(--border)' />
      <XAxis
        dataKey='nome'
        tick={tick}
        tickLine={false}
        axisLine={{ stroke: 'var(--border)' }}
        interval={0}
        // Poche categorie lunghe non si sovrappongono: vanno a capo/si accorciano.
        tickFormatter={(v: string) =>
          v.length > 14 ? `${v.slice(0, 13)}…` : v
        }
        height={punti.length > 6 ? 60 : 30}
        angle={punti.length > 6 ? -35 : 0}
        textAnchor={punti.length > 6 ? 'end' : 'middle'}
      />
      <YAxis
        tick={tick}
        tickLine={false}
        axisLine={false}
        tickFormatter={(v) => compatto.format(v)}
        width={56}
      />
    </>
  )
}

/** Un pannello per misura: due misure di scala diversa non condividono mai lo stesso asse. */
function PannelliMisure({
  r,
  rendi,
}: {
  r: Risultato
  rendi: (punti: Punto[], i: number, altezza: number) => ReactNode
}) {
  const molte = r.misureLabel.length > 1
  return (
    <div className='grid gap-4'>
      {r.misureLabel.map((label, i) => (
        <figure key={i} className='grid gap-1'>
          {molte && (
            <figcaption className='text-xs font-medium text-muted-foreground'>
              {etichettaMisura(label)}
            </figcaption>
          )}
          {rendi(perMisura(r, i), i, molte ? 190 : 260)}
        </figure>
      ))}
    </div>
  )
}

function Barre({ r }: { r: Risultato }) {
  return (
    <PannelliMisure
      r={r}
      rendi={(punti, i, altezza) => (
        <ResponsiveContainer width='100%' height={altezza}>
          <BarChart
            data={punti}
            margin={{ top: 8, right: 8, bottom: 0, left: 0 }}
          >
            {assi(punti)}
            <Tooltip
              contentStyle={stileTooltip}
              formatter={(v) => numero.format(Number(v))}
              cursor={{ fill: 'var(--muted)', opacity: 0.5 }}
            />
            <Bar
              dataKey='valore'
              name={etichettaMisura(r.misureLabel[i])}
              fill={COLORI[i]}
              radius={[4, 4, 0, 0]}
              maxBarSize={40}
            />
          </BarChart>
        </ResponsiveContainer>
      )}
    />
  )
}

function BarreStacked({
  r,
  ordinePer,
}: {
  r: Risultato
  ordinePer: number | null
}) {
  const molte = r.misureLabel.length > 1
  return (
    <div className='grid gap-4'>
      {r.misureLabel.map((label, i) => {
        const { punti, serie } = datiStacked(r, i, ordinePer)
        const altezza = molte ? 190 : 260
        return (
          <figure key={i} className='grid gap-1'>
            {molte && (
              <figcaption className='text-xs font-medium text-muted-foreground'>
                {etichettaMisura(label)}
              </figcaption>
            )}
            <ResponsiveContainer width='100%' height={altezza}>
              <BarChart
                data={punti}
                margin={{ top: 8, right: 8, bottom: 0, left: 0 }}
              >
                {assi(punti)}
                <Tooltip
                  contentStyle={stileTooltip}
                  formatter={(v) => numero.format(Number(v))}
                  cursor={{ fill: 'var(--muted)', opacity: 0.5 }}
                />
                <Legend
                  formatter={(v) => (
                    <span style={{ color: 'var(--foreground)' }}>{v}</span>
                  )}
                />
                {serie.map((s, indice) => (
                  <Bar
                    key={s.key}
                    dataKey={s.key}
                    name={s.nome}
                    stackId='gruppi'
                    fill={s.colore}
                    radius={
                      indice === serie.length - 1
                        ? ([4, 4, 0, 0] as const)
                        : 0
                    }
                    maxBarSize={40}
                  />
                ))}
              </BarChart>
            </ResponsiveContainer>
          </figure>
        )
      })}
    </div>
  )
}

function Linee({ r }: { r: Risultato }) {
  return (
    <PannelliMisure
      r={r}
      rendi={(punti, i, altezza) => (
        <ResponsiveContainer width='100%' height={altezza}>
          <LineChart
            data={punti}
            margin={{ top: 8, right: 12, bottom: 0, left: 0 }}
          >
            {assi(punti)}
            <Tooltip
              contentStyle={stileTooltip}
              formatter={(v) => numero.format(Number(v))}
            />
            <Line
              type='monotone'
              dataKey='valore'
              name={etichettaMisura(r.misureLabel[i])}
              stroke={COLORI[i]}
              strokeWidth={2}
              dot={{
                r: 4,
                stroke: 'var(--card)',
                strokeWidth: 2,
                fill: COLORI[i],
              }}
              activeDot={{ r: 5 }}
            />
          </LineChart>
        </ResponsiveContainer>
      )}
    />
  )
}

/**
 * Prime 3 fette + «Altri» (solo per conteggi e somme, dove sommare il resto ha senso). Le fette vanno sempre
 * dalla più grande, anche se il componente ordina per un raggruppamento: l'ordine scelto vale per la tabella.
 */
function fette(r: Risultato, sommabile: boolean) {
  const valide = r.righe
    .map((riga) => ({
      nome: nomeGruppo(riga, r.dimensioniLabel.length),
      valore: (riga.m0 as number | null) ?? 0,
    }))
    .filter((x) => x.valore > 0)
    .sort((a, b) => b.valore - a.valore)
  const prime = valide.slice(0, 3).map((x, i) => ({ ...x, colore: COLORI[i] }))
  const resto = valide.slice(3).reduce((s, x) => s + x.valore, 0)
  return sommabile && resto > 0
    ? [...prime, { nome: 'Altri', valore: resto, colore: COLORE_ALTRI }]
    : prime
}

function Torta({ r, sommabile }: { r: Risultato; sommabile: boolean }) {
  const dati = useMemo(() => fette(r, sommabile), [r, sommabile])
  return (
    <ResponsiveContainer width='100%' height={260}>
      <PieChart>
        <Pie
          data={dati}
          dataKey='valore'
          nameKey='nome'
          innerRadius={55}
          outerRadius={95}
          paddingAngle={2}
          stroke='var(--card)'
          strokeWidth={2}
        >
          {dati.map((d, i) => (
            <Cell key={i} fill={d.colore} />
          ))}
        </Pie>
        <Tooltip
          contentStyle={stileTooltip}
          formatter={(v) => numero.format(Number(v))}
        />
        {/* Il testo della legenda resta nel colore del testo: l'identità la porta il quadratino. */}
        <Legend
          formatter={(v) => (
            <span style={{ color: 'var(--foreground)' }}>{v}</span>
          )}
        />
      </PieChart>
    </ResponsiveContainer>
  )
}

/**
 * I grafici veri e propri (recharts, ~450 KB): grafico.tsx li carica in pigro solo quando serve un grafico
 * e non una tabella, così la Home e le dashboard di soli numeri non li scaricano.
 */
export function GraficoRecharts({
  r,
  viz,
  sommabile,
  ordinePer = null,
}: {
  r: Risultato
  viz: Viz
  sommabile: boolean
  /** Indice del raggruppamento scelto per ordinare; null = prima misura decrescente (l'ordine del server). */
  ordinePer?: number | null
}) {
  if (viz === 'barre') return <Barre r={r} />
  if (viz === 'barre-stacked')
    return <BarreStacked r={r} ordinePer={ordinePer} />
  if (viz === 'linee') return <Linee r={r} />
  if (viz === 'torta') return <Torta r={r} sommabile={sommabile} />
  return null
}

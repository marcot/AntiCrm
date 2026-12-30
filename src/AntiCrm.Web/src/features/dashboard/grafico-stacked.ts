import type { Risultato } from './api'
import {
  COLORE_ALTRI,
  COLORI,
  formattaDimensione,
  MAX_CATEGORIE,
} from './grafico-formato'

export type SerieStacked = {
  key: string
  nome: string
  totale: number
  colore: string
}
export type PuntoStacked = {
  nome: string
  [key: string]: string | number | null
}

/**
 * Pivot d0 × d1: le prime tre serie hanno un colore dedicato, le altre confluiscono in «Altri».
 * Colonne e serie vanno per totale decrescente, salvo il raggruppamento scelto per ordinare (`ordinePer`):
 * quello mantiene l'ordine delle righe, già ordinate dal server.
 */
export function datiStacked(
  r: Risultato,
  misura: number,
  ordinePer: number | null = null
) {
  const categorie = new Map<
    string,
    { nome: string; totale: number; valori: Map<string, number> }
  >()
  const serie = new Map<string, { key: string; nome: string; totale: number }>()

  for (const riga of r.righe) {
    const nomeCategoria = formattaDimensione(riga.d0)
    const chiaveCategoria = JSON.stringify(riga.d0) ?? nomeCategoria
    const nomeSerie = formattaDimensione(riga.d1)
    const chiaveSerie = JSON.stringify(riga.d1) ?? nomeSerie
    const valore = riga[`m${misura}`]
    const numeroValore =
      typeof valore === 'number' && Number.isFinite(valore) ? valore : 0

    let categoria = categorie.get(chiaveCategoria)
    if (!categoria) {
      categoria = { nome: nomeCategoria, totale: 0, valori: new Map() }
      categorie.set(chiaveCategoria, categoria)
    }

    let gruppo = serie.get(chiaveSerie)
    if (!gruppo) {
      gruppo = { key: `s${serie.size}`, nome: nomeSerie, totale: 0 }
      serie.set(chiaveSerie, gruppo)
    }

    categoria.totale += numeroValore
    categoria.valori.set(
      gruppo.key,
      (categoria.valori.get(gruppo.key) ?? 0) + numeroValore
    )
    gruppo.totale += numeroValore
  }

  const ordinate =
    ordinePer === 1
      ? [...serie.values()]
      : [...serie.values()].sort((a, b) => b.totale - a.totale)
  const principali: SerieStacked[] = ordinate
    .slice(0, COLORI.length)
    .map((s, i) => ({ ...s, colore: COLORI[i]! }))
  const altre = ordinate.slice(COLORI.length)
  const serieVisibili = altre.length
    ? [
        ...principali,
        { key: 'altri', nome: 'Altri', totale: 0, colore: COLORE_ALTRI },
      ]
    : principali

  const punti: PuntoStacked[] = (
    ordinePer === 0
      ? [...categorie.values()]
      : [...categorie.values()].sort(
          (a, b) => b.totale - a.totale || a.nome.localeCompare(b.nome, 'it-IT')
        )
  )
    .slice(0, MAX_CATEGORIE)
    .map((categoria) => {
      const punto: PuntoStacked = { nome: categoria.nome }
      for (const s of principali)
        punto[s.key] = categoria.valori.get(s.key) ?? 0
      if (altre.length)
        punto.altri = altre.reduce(
          (totale, s) => totale + (categoria.valori.get(s.key) ?? 0),
          0
        )
      return punto
    })

  return { punti, serie: serieVisibili }
}

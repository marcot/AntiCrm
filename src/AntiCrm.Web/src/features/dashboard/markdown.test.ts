import { describe, expect, it } from 'vitest'
import { inline, parseMarkdown } from './markdown'

describe('markdown dei componenti di testo', () => {
  it('riconosce titoli, paragrafi, elenchi, citazioni e linee', () => {
    const b = parseMarkdown(
      "# Titolo\n\nUna riga\ne un'altra\n\n- uno\n- due\n\n1. primo\n2. secondo\n\n> nota\n\n---"
    )
    expect(b.map((x) => x.t)).toEqual([
      'titolo',
      'paragrafo',
      'elenco',
      'elenco',
      'citazione',
      'linea',
    ])
    expect(b[0]).toMatchObject({ t: 'titolo', livello: 1 })
    expect(b[1]).toMatchObject({
      t: 'paragrafo',
      v: [
        { t: 'testo', v: 'Una riga' },
        { t: 'a-capo' },
        { t: 'testo', v: "e un'altra" },
      ],
    })
    expect(b[2]).toMatchObject({ ordinato: false })
    expect((b[2] as { voci: unknown[] }).voci).toHaveLength(2)
    expect(b[3]).toMatchObject({ ordinato: true })
  })

  it('grassetto, corsivo, codice e link, anche annidati', () => {
    expect(inline('a **b _c_** `d` [e](https://x.it)')).toEqual([
      { t: 'testo', v: 'a ' },
      {
        t: 'grassetto',
        v: [
          { t: 'testo', v: 'b ' },
          { t: 'corsivo', v: [{ t: 'testo', v: 'c' }] },
        ],
      },
      { t: 'testo', v: ' ' },
      { t: 'codice', v: 'd' },
      { t: 'testo', v: ' ' },
      { t: 'link', href: 'https://x.it', v: [{ t: 'testo', v: 'e' }] },
    ])
  })

  it('non rende cliccabili i link con indirizzi pericolosi e non interpreta HTML', () => {
    const j = inline('[clicca](javascript:alert(1))')
    expect(j.some((n) => n.t === 'link')).toBe(false)
    const h = inline('<img src=x onerror=alert(1)>')
    expect(h).toEqual([{ t: 'testo', v: '<img src=x onerror=alert(1)>' }])
    expect(inline('[ok](mailto:a@b.it)')[0]).toMatchObject({ t: 'link' })
  })

  it('un asterisco isolato o una moltiplicazione restano testo', () => {
    expect(inline('2 * 3 * 4')).toEqual([{ t: 'testo', v: '2 * 3 * 4' }])
  })
})

import { describe, expect, it } from 'vitest'
import { inline, parseMarkdown, type Inline } from './markdown'

describe('markdown: comportamento effettivo del parser', () => {
  it('inline: bold all\'inizio → nessun elemento "testo" leading', () => {
    const result = inline('**grassetto** *corsivo*')
    // Bold all'inizio: non c'è testo "before", quindi niente elemento testo iniziale
    expect(result.map(n => n.t)).toEqual(['grassetto', 'testo', 'corsivo'])
  })

  it('inline: bold nel mezzo → testo leading + trailing', () => {
    const result = inline('Ciao **mondo** e mondo')
    expect(result.map(n => n.t)).toEqual(['testo', 'grassetto', 'testo'])
  })

  it('parser: titolo con trailing # → spazio after text è rimosso', () => {
    const blocchi = parseMarkdown('## Titolo ##')
    // Il regex \s*#*\s*$ cattura spazio+#+spazio → "Titolo" senza spazio trailing
    expect((blocchi[0] as { v: Inline[] }).v).toEqual([{ t: 'testo', v: 'Titolo' }])
  })

  it('parser: titolo senza trailing # → spazio after text è rimosso', () => {
    const blocchi = parseMarkdown('### Titolo ###')
    expect((blocchi[0] as { v: Inline[] }).v).toEqual([{ t: 'testo', v: 'Titolo' }])
  })

  it('parser: citazione multi-riga con bold', () => {
    const blocchi = parseMarkdown('> **nota importante**\n> con corsivo *qui*')
    expect(blocchi).toHaveLength(1)
    expect(blocchi[0].t).toBe('citazione')
    // La prima riga inizia con bold → grassetto come primo elemento
    const v = (blocchi[0] as { v: Inline[] }).v
    expect(v[0]).toMatchObject({ t: 'grassetto' })
    expect(v[1]).toMatchObject({ t: 'a-capo' })
    // La seconda riga: testo prima di corsivo
    expect(v[2]).toMatchObject({ t: 'testo', v: 'con corsivo ' })
    expect(v[3]).toMatchObject({ t: 'corsivo' })
  })

  it('inline: grassetto annidato in citazione → corretto', () => {
    // Simula cosa succede in una citazione: le righe sono unite con a-capo
    const riga1 = inline('**nota importante**')
    const riga2 = inline('con corsivo *qui*')
    expect(riga1).toEqual([{ t: 'grassetto', v: [{ t: 'testo', v: 'nota importante' }] }])
    expect(riga2).toEqual([
      { t: 'testo', v: 'con corsivo ' },
      { t: 'corsivo', v: [{ t: 'testo', v: 'qui' }] },
    ])
  })
})

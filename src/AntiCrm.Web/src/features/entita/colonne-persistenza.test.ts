import { describe, expect, it } from 'vitest'
import {
  chiaveColonne,
  leggiColonnePersistite,
  normalizzaColonne,
  salvaColonnePersistite,
  type ColumnPreferenceStorage,
} from './colonne-persistenza'

type TestColumn = { key: string; defaultVisibile: boolean }

const catalogoIniziale: TestColumn[] = [
  { key: 'nome', defaultVisibile: true },
  { key: 'email', defaultVisibile: true },
  { key: 'telefono', defaultVisibile: false },
]

const storageDiTest = (): ColumnPreferenceStorage => {
  const valori = new Map<string, string>()
  return {
    getItem: (key) => valori.get(key) ?? null,
    setItem: (key, value) => valori.set(key, value),
  }
}

describe('persistenza delle colonne', () => {
  it('mantiene la selezione e aggiunge solo i nuovi default del catalogo', () => {
    const storage = storageDiTest()
    const chiave = chiaveColonne('utente-1', 'Azienda', 0)

    salvaColonnePersistite(storage, chiave, ['email'], catalogoIniziale)

    const catalogoAggiornato: TestColumn[] = [
      { key: 'nome', defaultVisibile: true },
      { key: 'email', defaultVisibile: true },
      { key: 'telefono', defaultVisibile: false },
      { key: 'settore', defaultVisibile: true },
    ]

    expect(
      leggiColonnePersistite(storage, chiave, catalogoAggiornato, [
        'nome',
        'email',
      ])
    ).toEqual(['email', 'settore'])
  })

  it('ignora colonne non più disponibili e usa i default quando non resta nulla', () => {
    const storage = storageDiTest()
    const chiave = chiaveColonne('utente-1', 'Contatto', 0)
    storage.setItem(
      chiave,
      JSON.stringify({
        columns: ['colonna-rimossa'],
        catalog: ['colonna-rimossa'],
      })
    )

    expect(
      leggiColonnePersistite(storage, chiave, catalogoIniziale, [
        'nome',
        'email',
      ])
    ).toEqual(['nome', 'email'])
  })

  it('usa la prima colonna disponibile come ultima difesa', () => {
    expect(normalizzaColonne([], [{ key: 'id' }], [])).toEqual(['id'])
  })

  it('ignora dati corrotti e storage non disponibile', () => {
    const storage = storageDiTest()
    const chiave = chiaveColonne('utente-1', 'Azienda', 0)
    storage.setItem(chiave, '{non-json')

    expect(
      leggiColonnePersistite(storage, chiave, catalogoIniziale, ['nome'])
    ).toBeUndefined()
    expect(
      leggiColonnePersistite(undefined, chiave, catalogoIniziale, ['nome'])
    ).toBeUndefined()
    expect(() =>
      salvaColonnePersistite(undefined, chiave, ['nome'], catalogoIniziale)
    ).not.toThrow()
  })

  it('non propaga gli errori del browser durante la lettura e la scrittura', () => {
    const chiave = chiaveColonne('utente-1', 'Azienda', 0)
    const storage: ColumnPreferenceStorage = {
      getItem: () => {
        throw new Error('storage bloccato')
      },
      setItem: () => {
        throw new Error('storage pieno')
      },
    }

    expect(
      leggiColonnePersistite(storage, chiave, catalogoIniziale, ['nome'])
    ).toBeUndefined()
    expect(() =>
      salvaColonnePersistite(storage, chiave, ['nome'], catalogoIniziale)
    ).not.toThrow()
  })

  it('isola utente, lista e vista nella chiave di persistenza', () => {
    expect(chiaveColonne('utente-1', 'Azienda', 0)).not.toBe(
      chiaveColonne('utente-1', 'Contatto', 0)
    )
    expect(chiaveColonne('utente-1', 'Azienda', 0)).not.toBe(
      chiaveColonne('utente-1', 'Azienda', 12)
    )
    expect(chiaveColonne('utente-1', 'Azienda', 0)).not.toBe(
      chiaveColonne('utente-2', 'Azienda', 0)
    )
  })
})

import { expect, test } from '@playwright/test'
import { login } from './helpers'

test('campo calcolato: la scelta e la formula seguono il mapping delle colonne', async ({
  page,
}) => {
  await login(page)
  const richieste: {
    colonna: number
    mapping: { colonna: number; target: string }[]
    entita: string
  }[] = []
  await page.route('**/api/import/target', (route) =>
    route.fulfill({
      json: [
        {
          key: 'azienda.ragioneSociale',
          label: 'Ragione sociale',
          gruppo: 'Azienda',
        },
        { key: 'azienda.fatturato', label: 'Fatturato', gruppo: 'Azienda' },
      ],
    })
  )
  await page.route('**/api/import/upload', (route) =>
    route.fulfill({
      json: {
        fileId: 'esempio.xlsx',
        nome: 'esempio.xlsx',
        fogli: [{ nome: 'Foglio1', righe: 1 }],
      },
    })
  )
  await page.route('**/api/import/anteprima', (route) =>
    route.fulfill({
      json: {
        righe: 1,
        colonne: [
          {
            indice: 0,
            lettera: 'A',
            nome: 'Ragione sociale',
            soloFormule: false,
            esempi: ['Test'],
            suggerito: 'azienda.ragioneSociale',
            formula: null,
          },
          {
            indice: 1,
            lettera: 'B',
            nome: 'Fatturato',
            soloFormule: false,
            esempi: ['100'],
            suggerito: null,
            formula: null,
          },
          {
            indice: 2,
            lettera: 'C',
            nome: 'Doppio',
            soloFormule: true,
            esempi: ['200'],
            suggerito: null,
            formula: 'B2*2',
          },
          {
            indice: 3,
            lettera: 'D',
            nome: 'Quadruplo',
            soloFormule: true,
            esempi: ['400'],
            suggerito: null,
            formula: 'C2*2',
          },
        ],
      },
    })
  )
  await page.route('**/api/import/formula', (route) => {
    const richiesta = route.request().postDataJSON()
    richieste.push(richiesta)
    const dipendeDaFormula = richiesta.colonna === 3
    const riferimento = dipendeDaFormula
      ? { colonna: 2, target: 'azienda.custom.doppio' }
      : { colonna: 1, target: 'azienda.fatturato' }
    const mappato = richiesta.mapping.some(
      (m: { colonna: number; target: string }) =>
        m.colonna === riferimento.colonna && m.target === riferimento.target
    )
    return route.fulfill({
      json: {
        nome: dipendeDaFormula ? 'Quadruplo' : 'Doppio',
        formula: dipendeDaFormula ? 'C2*2' : 'B2*2',
        colonne: mappato ? [dipendeDaFormula ? 'C' : 'B'] : [],
        espressione: mappato
          ? dipendeDaFormula
            ? '[custom.doppio]*2'
            : richiesta.entita === 'Contatto'
              ? '[azienda.fatturato]*2'
              : '[fatturato]*2'
          : null,
        errore: mappato
          ? null
          : `La colonna ${dipendeDaFormula ? 'C' : 'B'} è usata dalla formula ma non è associata a nessun campo`,
      },
    })
  })

  await page.goto('/app/setup/import')
  await page
    .getByLabel('File')
    .setInputFiles({
      name: 'esempio.xlsx',
      mimeType:
        'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
      buffer: Buffer.from('test'),
    })
  await page.getByRole('button', { name: 'Continua' }).click()
  await expect(
    page.getByRole('heading', { name: 'Associa le colonne' })
  ).toBeVisible()
  await page
    .getByRole('button', { name: 'Crea campo calcolato dalla formula' })
    .first()
    .click()

  const destinazione = page.getByRole('combobox', {
    name: 'Campo per la colonna Doppio',
  })
  const espressione = page.getByRole('textbox', {
    name: 'Espressione del campo calcolato per Doppio',
  })
  await expect(destinazione).toContainText('Campo calcolato: Doppio')
  await expect(
    page.getByText(
      'La colonna B è usata dalla formula ma non è associata a nessun campo'
    )
  ).toBeVisible()
  await expect(espressione).toHaveValue('')

  await page
    .getByRole('combobox', { name: 'Campo per la colonna Fatturato' })
    .click()
  await page.getByRole('option', { name: 'Fatturato', exact: true }).click()
  await expect(espressione).toHaveValue('[fatturato]*2')
  await expect(destinazione).toContainText('Campo calcolato: Doppio')
  expect(richieste.at(-1)?.mapping).toEqual([
    { colonna: 0, target: 'azienda.ragioneSociale' },
    { colonna: 1, target: 'azienda.fatturato' },
  ])

  await page
    .getByRole('button', { name: 'Crea campo calcolato dalla formula' })
    .click()
  const espressioneDipendente = page.getByRole('textbox', {
    name: 'Espressione del campo calcolato per Quadruplo',
  })
  await expect(espressioneDipendente).toHaveValue('[custom.doppio]*2')
  expect(richieste.at(-1)?.mapping).toContainEqual({
    colonna: 2,
    target: 'azienda.custom.doppio',
  })
  await expect(
    page.getByRole('combobox', { name: 'Campo per la colonna Quadruplo' })
  ).toContainText('Campo calcolato: Quadruplo')

  await page
    .getByRole('combobox', { name: 'Entità del campo calcolato per Doppio' })
    .click()
  await page.getByRole('option', { name: 'Contatto', exact: true }).click()
  await expect(espressione).toHaveValue('[azienda.fatturato]*2')
  await expect(espressioneDipendente).toHaveValue('')
  await expect(
    page.getByText(
      'La colonna C è usata dalla formula ma non è associata a nessun campo'
    )
  ).toBeVisible()
  expect(richieste.filter((r) => r.colonna === 2).at(-1)?.entita).toBe(
    'Contatto'
  )
})

test('campo calcolato: la formula che legge campi del Contatto sposta l’entità da sola', async ({
  page,
}) => {
  await login(page)
  await page.route('**/api/import/target', (route) =>
    route.fulfill({
      json: [
        {
          key: 'azienda.ragioneSociale',
          label: 'Ragione sociale',
          gruppo: 'Azienda',
        },
        { key: 'contatto.ruolo', label: 'Ruolo', gruppo: 'Contatto' },
      ],
    })
  )
  await page.route('**/api/import/upload', (route) =>
    route.fulfill({
      json: {
        fileId: 'esempio.xlsx',
        nome: 'esempio.xlsx',
        fogli: [{ nome: 'Foglio1', righe: 1 }],
      },
    })
  )
  await page.route('**/api/import/anteprima', (route) =>
    route.fulfill({
      json: {
        righe: 1,
        colonne: [
          {
            indice: 0,
            lettera: 'A',
            nome: 'Ragione sociale',
            soloFormule: false,
            esempi: ['Test'],
            suggerito: 'azienda.ragioneSociale',
            formula: null,
          },
          {
            indice: 1,
            lettera: 'B',
            nome: 'Ruolo',
            soloFormule: false,
            esempi: ['CTO'],
            suggerito: 'contatto.ruolo',
            formula: null,
          },
          {
            indice: 2,
            lettera: 'C',
            nome: 'Prompt',
            soloFormule: true,
            esempi: [],
            suggerito: null,
            formula: '"Ruolo: " & B2',
          },
        ],
      },
    })
  )
  // La formula cita una colonna del Contatto: sull'Azienda non è traducibile, sul Contatto sì.
  await page.route('**/api/import/formula', (route) => {
    const richiesta = route.request().postDataJSON() as { entita: string }
    const suAzienda = richiesta.entita === 'Azienda'
    return route.fulfill({
      json: {
        nome: 'Prompt',
        formula: '"Ruolo: " & B2',
        colonne: suAzienda ? [] : ['B'],
        espressione: suAzienda ? null : '"Ruolo: " & [ruolo]',
        errore: suAzienda
          ? 'La colonna B è associata a un campo del Contatto: crea il campo calcolato sul Contatto'
          : null,
        entitaSuggerita: suAzienda ? 'Contatto' : null,
      },
    })
  })

  await page.goto('/app/setup/import')
  await page
    .getByLabel('File')
    .setInputFiles({
      name: 'esempio.xlsx',
      mimeType:
        'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
      buffer: Buffer.from('test'),
    })
  await page.getByRole('button', { name: 'Continua' }).click()
  await expect(
    page.getByRole('heading', { name: 'Associa le colonne' })
  ).toBeVisible()

  const riga = page.locator('tr').filter({ hasText: 'Prompt' }).first()
  await riga
    .getByRole('button', { name: 'Crea campo calcolato dalla formula' })
    .click()
  await expect(
    riga.getByRole('combobox', { name: /Entità del campo calcolato/ })
  ).toContainText('Contatto')
  await expect(
    riga.getByRole('textbox', { name: /Espressione del campo calcolato/ })
  ).toHaveValue('"Ruolo: " & [ruolo]')
  await expect(
    riga.getByText('La colonna B è associata a un campo del Contatto')
  ).toHaveCount(0)
})

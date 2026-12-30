import { expect, test } from '@playwright/test'
import { login } from './helpers'

test('viste salvate di un oggetto custom: recupero di ricerca, filtro, ordinamento e colonne', async ({
  page,
}) => {
  test.setTimeout(45_000)
  await login(page)
  const tipo = 987654321
  const path = `/api/oggetti/${tipo}`
  const viste: Record<string, unknown>[] = []
  let definizioneSalvata: Record<string, unknown> | undefined

  await page.route(`**${path}/catalogo`, (route) =>
    route.fulfill({
      json: [
        {
          key: 'titolo',
          label: 'Titolo',
          tipo: 'Testo',
          gruppo: 'Progetto',
          defaultVisibile: true,
          operatori: ['contains', 'eq'],
          opzioni: null,
        },
        {
          key: 'custom.nome',
          label: 'Nome',
          tipo: 'Testo',
          gruppo: 'Progetto',
          defaultVisibile: true,
          operatori: ['contains', 'eq'],
          opzioni: null,
        },
        {
          key: 'custom.budget',
          label: 'Budget',
          tipo: 'Numero',
          gruppo: 'Progetto',
          defaultVisibile: false,
          operatori: ['eq', 'gt'],
          opzioni: null,
        },
      ],
    })
  )
  await page.route(`**${path}/query`, (route) =>
    route.fulfill({
      json: {
        total: 1,
        columns: ['titolo', 'custom.nome'],
        rows: [
          {
            id: 12,
            version: 1,
            titolo: 'Alfa',
            'custom.nome': 'Alfa',
            'custom.budget': 100,
          },
        ],
      },
    })
  )
  await page.route(`**${path}/viste`, (route) => {
    if (route.request().method() === 'GET')
      return route.fulfill({ json: viste })
    const body = route.request().postDataJSON()
    definizioneSalvata = body.definizione
    viste.push({
      id: 9,
      oggettoCustomId: tipo,
      nome: body.nome,
      condivisa: body.condivisa,
      ownerId: 'admin',
      mia: true,
      definizione: { ...body.definizione, page: 1 },
      updatedAt: new Date().toISOString(),
    })
    return route.fulfill({ json: viste[0] })
  })
  const oggetto = {
    id: tipo,
    name: 'progetto',
    nome: 'Progetto',
    plurale: 'Progetti',
    campoTitolo: 'nome',
    attivo: true,
  }
  await page.route(`**${path}`, (route) =>
    route.fulfill({ json: { oggetto, campi: [] } })
  )
  await page.route('**/api/oggetti/by-name/progetto', (route) =>
    route.fulfill({ json: { oggetto, campi: [] } })
  )

  await page.goto('/app/objects/progetto')
  await expect(page.getByRole('heading', { name: 'Progetti' })).toBeVisible()
  await page.getByLabel('Cerca per titolo').fill('Alfa')
  await page.getByRole('combobox', { name: 'Filtra per campo' }).click()
  await page.getByRole('option', { name: 'Nome', exact: true }).click()
  await page.getByLabel('Contiene').fill('Alfa')
  await page.getByRole('combobox', { name: 'Ordina' }).click()
  await page.getByRole('option', { name: 'Budget', exact: true }).click()
  await page
    .getByRole('button', { name: 'Ordine ascendente: passa a decrescente' })
    .click()
  await page.getByText('Colonne (2)', { exact: true }).click()
  await page.getByRole('checkbox', { name: 'Budget' }).check()
  await page.getByRole('button', { name: 'Salva vista…' }).click()
  await page.getByRole('dialog').getByRole('textbox', { name: 'Nome' }).fill('Progetti Alfa')
  await page.getByRole('button', { name: 'Salva', exact: true }).click()
  await expect(
    page.getByRole('button', { name: /Viste salvate: Progetti Alfa/ })
  ).toBeVisible()
  expect(definizioneSalvata).toMatchObject({
    q: 'Alfa',
    filters: [{ field: 'custom.nome', op: 'contains', value: 'Alfa' }],
    sort: [{ field: 'custom.budget', desc: true }],
    columns: ['titolo', 'custom.nome', 'custom.budget'],
  })

  await page
    .getByRole('button', { name: /Viste salvate: Progetti Alfa/ })
    .click()
  await page.getByRole('menuitem', { name: 'Tutti i record' }).click()
  await expect(page.getByLabel('Cerca per titolo')).toHaveValue('')
  await page
    .getByRole('button', { name: /Viste salvate: Tutti i record/ })
    .click()
  await page.getByRole('menuitem', { name: 'Progetti Alfa', exact: true }).click()
  await expect(page.getByLabel('Cerca per titolo')).toHaveValue('Alfa')
  await expect(
    page.getByRole('combobox', { name: 'Filtra per campo' })
  ).toContainText('Nome')
  await expect(page.getByLabel('Contiene')).toHaveValue('Alfa')
  await expect(page.getByRole('combobox', { name: 'Ordina' })).toContainText(
    'Budget'
  )
  await expect(
    page.getByRole('button', {
      name: 'Ordine decrescente: passa ad ascendente',
    })
  ).toBeVisible()
  await expect(page.getByText('Colonne (3)', { exact: true })).toBeVisible()
})

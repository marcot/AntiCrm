import { expect, test } from '@playwright/test'
import { login } from './helpers'

// Trova referenti importa tutti: nella scheda Azienda i contatti dei Ruoli cercati hanno il badge della
// categoria con la priorità e vengono dopo il principale e prima degli altri. L'elenco è la stessa lista dei
// Contatti, limitata all'Azienda con un filtro fisso: l'ordine lo chiede la pagina, lo applica il server.
test('scheda azienda: badge della categoria di ruolo e ordine per priorità', async ({ page }) => {
  test.setTimeout(45_000)
  await login(page)
  const id = 987654324
  const riga = (n: number, nome: string, ruolo: string, categoria: string | null, priorita: number | null, principale = false) => ({
    id: n, nomeCompleto: nome, ruolo, email: null, telefono: null, esitoVerificaEmail: null, statoImpiego: 'Non verificato',
    principale, attivo: true, ruoloCercato: categoria, prioritaRuolo: priorita,
  })
  await page.route(`**/api/aziende/${id}`, (route) =>
    route.fulfill({
      json: {
        id, crmKey: 'A-999999', version: 1,
        campi: { ragioneSociale: 'Acme Referenti e2e', qualifica: 'Da valutare' },
        customFields: {}, chiavi: [],
        contatti: [{ id: 1 }, { id: 2 }, { id: 3 }],
        audit: { createdAt: '2026-10-01T08:00:00Z', createdBy: null, updatedAt: '2026-10-01T08:00:00Z', updatedBy: null },
      },
    })
  )
  let richiesta: { filters?: { field: string; op: string; value?: unknown }[]; sort?: { field: string; desc: boolean }[] } | null = null
  await page.route('**/api/contatti/query', (route) => {
    richiesta = route.request().postDataJSON()
    return route.fulfill({
      json: {
        total: 3,
        columns: [],
        rows: [
          riga(1, 'Anna Verdi', 'Head of Partnerships', 'Partnership e alleanze', 1, true),
          riga(2, 'Paola Blu', 'CEO', 'CEO, fondatore, proprietario', 9),
          riga(3, 'Luca Neri', 'Software Engineer', null, null),
        ],
      },
    })
  })

  await page.goto(`/app/companies/${id}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Acme Referenti e2e' })).toBeVisible()
  await page.getByRole('tab', { name: /Contatti/ }).click()
  const righe = page.getByRole('row')
  await expect(righe.nth(1)).toContainText('Anna Verdi')
  await expect(righe.nth(1)).toContainText('Principale')
  await expect(righe.nth(1)).toContainText('1 · Partnership e alleanze')
  await expect(righe.nth(2)).toContainText('9 · CEO, fondatore, proprietario')
  await expect(righe.nth(3)).toContainText('Luca Neri')
  await expect(righe.nth(3)).not.toContainText('·')

  // La lista chiede solo i contatti di questa Azienda, il principale per primo e poi per priorità di ruolo.
  expect(richiesta!.filters).toEqual([{ field: 'azienda.crmKey', op: 'eq', value: 'A-999999' }])
  expect(richiesta!.sort).toEqual([
    { field: 'principale', desc: true },
    { field: 'prioritaRuolo', desc: false },
  ])
})

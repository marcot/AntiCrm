import { expect, test } from '@playwright/test'
import { login } from './helpers'

// Issue oggetti-custom/06: il menu ⌘K trova anche i record degli oggetti custom, raggruppati per tipo.
test('la ricerca rapida mostra i record custom e apre la scheda', async ({ page }) => {
  test.setTimeout(45_000)
  await login(page)
  const tipo = 987654323
  const vuoto = { json: { total: 0, columns: [], rows: [] } }
  await page.route('**/api/aziende/query', (route) => route.fulfill(vuoto))
  await page.route('**/api/contatti/query', (route) => route.fulfill(vuoto))
  await page.route('**/api/oggetti/ricerca**', (route) =>
    route.fulfill({ json: [{ id: 12, titolo: 'Progetto Alfa', tipo, name: 'progetto_e2e', plurale: 'Progetti e2e' }] })
  )
  // La scheda aperta non esiste davvero: basta che la navigazione porti al suo indirizzo.
  await page.route('**/api/oggetti/by-name/progetto_e2e', (route) => route.fulfill({ status: 404, json: { message: 'non trovato' } }))

  await page.keyboard.press('ControlOrMeta+k')
  const dialogo = page.getByRole('dialog')
  await dialogo.getByPlaceholder('Cerca aziende, contatti, record o pagine…').fill('alfa')
  await expect(dialogo.getByText('Progetti e2e')).toBeVisible()
  await dialogo.getByRole('option', { name: 'Progetto Alfa' }).click()
  await expect(page).toHaveURL(/\/objects\/progetto_e2e\/12$/)
})

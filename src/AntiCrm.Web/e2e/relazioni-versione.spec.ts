import { expect, test } from '@playwright/test'
import { login } from './helpers'

// Issue oggetti-custom/04: il cambio di un collegamento porta la versione del record; un conflitto dà un
// messaggio chiaro e, a collegamento riuscito, la scheda si rilegge per non andare in conflitto con sé stessa.
test('il collegamento invia la versione del record e rilegge la scheda', async ({ page }) => {
  test.setTimeout(45_000)
  await login(page)
  const tipo = 987654322
  const id = 55
  let version = 3
  let lettureRecord = 0
  const corpi: { destinazioneId: number | null; version?: number }[] = []
  const definizione = {
    id: 7, sorgenteTipo: 'oggetto', sorgenteOggettoId: tipo, destinazioneTipo: 'azienda', destinazioneOggettoId: null,
    name: 'cliente', etichetta: 'Cliente', etichettaInversa: 'Progetti', obbligatoria: false, attiva: true,
  }
  const oggetto = { id: tipo, name: 'progetto_e2e', nome: 'Progetto', plurale: 'Progetti', campoTitolo: 'nome', attivo: true }

  await page.route('**/api/oggetti', (route) => route.fulfill({ json: [oggetto] }))
  await page.route('**/api/oggetti/by-name/progetto_e2e', (route) =>
    route.fulfill({
      json: {
        oggetto,
        campi: [{ id: 1, oggettoCustomId: tipo, name: 'nome', etichetta: 'Nome', tipo: 'Testo', opzioni: null, obbligatorio: true, ordine: 0, attivo: true, visibileInLista: true, default: null, unico: false }],
      },
    }))
  await page.route(`**/api/oggetti/${tipo}`, (route) =>
    route.fulfill({
      json: {
        oggetto,
        campi: [{ id: 1, oggettoCustomId: tipo, name: 'nome', etichetta: 'Nome', tipo: 'Testo', opzioni: null, obbligatorio: true, ordine: 0, attivo: true, visibileInLista: true, default: null, unico: false }],
      },
    })
  )
  await page.route(`**/api/oggetti/${tipo}/records/${id}`, (route) => {
    lettureRecord++
    return route.fulfill({
      json: { id, oggettoCustomId: tipo, titolo: 'Sito nuovo', version, campi: { nome: 'Sito nuovo' }, createdAt: '2026-10-01T08:00:00Z', createdBy: null, updatedAt: '2026-10-01T08:00:00Z', updatedBy: null },
    })
  })
  await page.route(`**/api/oggetti/${tipo}/records/${id}/campi-calcolati`, (route) => route.fulfill({ json: { totale: 0, righe: [] } }))
  await page.route(`**/api/oggetti/${tipo}/records/${id}/storico**`, (route) => route.fulfill({ json: { total: 0, campi: [], rows: [] } }))
  await page.route('**/api/relazioni/schema**', (route) => route.fulfill({ json: [definizione] }))
  await page.route(`**/api/relazioni/oggetto/${id}/links`, (route) => route.fulfill({ json: [] }))
  await page.route('**/api/relazioni/lookup/azienda**', (route) => route.fulfill({ json: [{ id: 3, titolo: 'Alfa Srl' }] }))
  await page.route(`**/api/relazioni/7/record/${id}`, (route) => {
    const corpo = route.request().postDataJSON()
    corpi.push(corpo)
    if (corpi.length === 1)
      return route.fulfill({ status: 409, json: { message: 'Il record è stato modificato da un altro utente: ricarica la pagina e riprova.' } })
    version++
    return route.fulfill({ json: { version } })
  })

  await page.goto(`/app/objects/progetto_e2e/${id}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Sito nuovo' })).toBeVisible()
  const scegli = async () => {
    await page.getByRole('combobox', { name: 'Cliente' }).click()
    await page.getByRole('option', { name: 'Alfa Srl' }).click()
  }

  // Un altro utente ha già cambiato il record: conflitto, con il messaggio del server.
  await scegli()
  await expect(page.getByText('modificato da un altro utente')).toBeVisible()
  expect(corpi[0]).toEqual({ destinazioneId: 3, version: 3 })

  // Al secondo tentativo riesce e la scheda viene riletta con la versione nuova.
  const lettePrima = lettureRecord
  await scegli()
  await expect(page.getByText('Relazione aggiornata')).toBeVisible()
  expect(corpi[1]).toEqual({ destinazioneId: 3, version: 3 })
  await expect.poll(() => lettureRecord).toBeGreaterThan(lettePrima)
})

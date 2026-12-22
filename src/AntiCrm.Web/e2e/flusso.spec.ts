import fs from 'node:fs'
import { expect, test } from '@playwright/test'
import { axe, fileReale, login } from './helpers'

const shots = process.env.E2E_SHOTS

test('accesso, cruscotto e accessibilità delle pagine pubbliche', async ({ page }) => {
  await page.goto('/app/sign-in')
  await axe(page, 'login')
  await page.goto('/app/forgot-password')
  await axe(page, 'password dimenticata')
  await login(page)
  await axe(page, 'cruscotto')
})

test('un utente autenticato non torna al form di accesso', async ({ page }) => {
  await login(page)
  await page.goto('/app/sign-in')
  await expect(page).toHaveURL(/\/app\/$/)
  await expect(page.getByRole('heading', { name: 'Qualità dati', level: 1 })).toBeVisible()
})

test('scelta della lingua e catalogo dell’interfaccia', async ({ page }) => {
  await login(page)
  try {
    await page.goto('/app/setup/appearance')
    await page.locator('#appearance-language').selectOption('en')
    await expect(page.getByRole('heading', { name: 'Appearance', level: 1 })).toBeVisible()
    await page.goto('/app/companies')
    await expect(page.getByRole('heading', { name: 'Companies', level: 1 })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Companies', exact: true })).toBeVisible()
  } finally {
    await page.goto('/app/setup/appearance')
    await page.locator('#appearance-language').selectOption('auto')
    await expect(page.getByRole('heading', { name: 'Aspetto', level: 1 })).toBeVisible()
  }
})

test('import del file reale dal wizard', async ({ page }) => {
  const file = fileReale()
  test.skip(!file, 'file FINALE-*.xlsx assente')
  await login(page)
  await page.goto('/app/setup/import')
  await axe(page, 'import passo 1')
  await page.getByLabel('File').setInputFiles(file!)
  await expect(page.getByLabel('Foglio')).toBeVisible({ timeout: 30_000 })
  await page.getByRole('button', { name: 'Continua' }).click()
  await expect(page.getByRole('heading', { name: 'Associa le colonne' })).toBeVisible({ timeout: 30_000 })
  if (shots) await page.screenshot({ path: `${shots}/import-mapping.png` })
  await axe(page, 'import mapping')
  await page.getByRole('button', { name: 'Continua' }).click()
  await expect(page.getByText('Chiave di corrispondenza')).toBeVisible()
  await page.getByRole('button', { name: /Analizza/ }).click()
  await expect(page.getByRole('heading', { name: 'Anteprima del risultato' })).toBeVisible({ timeout: 60_000 })
  if (shots) await page.screenshot({ path: `${shots}/import-anteprima.png` })
  await axe(page, 'import anteprima')
  const applica = page.getByRole('button', { name: /^Applica/ })
  if (await applica.isEnabled()) {
    await applica.click()
    await expect(page.getByRole('heading', { name: 'Import completato' })).toBeVisible({ timeout: 120_000 })
  }
})

test('liste: ricerca, filtri, vista salvata, export', async ({ page }) => {
  await login(page)
  await page.goto('/app/companies')
  await expect(page.getByRole('heading', { name: 'Aziende', level: 1 })).toBeVisible()
  await expect(page.locator('tbody tr').first()).toBeVisible()
  if (shots) await page.screenshot({ path: `${shots}/aziende.png` })
  await axe(page, 'lista aziende')

  // Ricerca libera
  await page.getByLabel('Cerca aziende').fill('insoft')
  await expect(page).toHaveURL(/q=insoft/)
  await expect(page.locator('tbody tr').first()).toContainText(/insoft/i)
  await page.getByLabel('Cerca aziende').fill('')
  await expect(page).not.toHaveURL(/q=insoft/)

  // Filtro per qualifica
  await page.getByRole('button', { name: 'Filtra' }).click()
  await page.getByPlaceholder('Cerca campo…').fill('Qualifica')
  await page.getByRole('option', { name: 'Qualifica', exact: true }).click()
  await page.getByRole('checkbox', { name: 'Poco probabile' }).click()
  await page.getByRole('button', { name: 'Applica' }).click()
  await expect(page).toHaveURL(/f=/)
  await expect(page.getByRole('button', { name: /Rimuovi filtro: Qualifica è uno tra Poco probabile/ })).toBeVisible()
  if (shots) await page.screenshot({ path: `${shots}/aziende-filtrate.png` })

  // Salva vista
  await page.getByRole('button', { name: 'Salva vista…' }).click()
  const nomeVista = `E2E ${Date.now()}`
  await page.getByLabel('Nome').fill(nomeVista)
  await page.getByRole('button', { name: 'Salva', exact: true }).first().click()
  await expect(page.getByRole('button', { name: nomeVista })).toBeVisible()
  await expect(page).toHaveURL(/v=\d+/)

  // Export CSV e XLSX
  for (const [voce, ext] of [[/CSV/, 'csv'], [/Excel/, 'xlsx']] as const) {
    await page.getByRole('button', { name: 'Esporta' }).click()
    const [dl] = await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: voce }).click()])
    expect(dl.suggestedFilename()).toMatch(new RegExp(`\\.${ext}$`))
    const p = await dl.path()
    const size = fs.statSync(p!).size
    expect(size).toBeGreaterThan(50)
    if (ext === 'csv') {
      const txt = fs.readFileSync(p!, 'utf8')
      expect(txt.charCodeAt(0)).toBe(0xfeff)
      expect(txt.split('\r\n')[0]).toContain('"Ragione sociale"')
    }
  }

  // Elimina la vista appena creata dal menù (ogni vista propria ha la sua azione Elimina)
  await page.getByRole('button', { name: /Viste salvate/ }).click()
  await page.getByLabel(`Elimina la vista ${nomeVista}`).click()
  await page.getByRole('button', { name: 'Elimina' }).click()
  await expect(page.getByText('Vista eliminata')).toBeVisible()
  await expect(page.getByRole('button', { name: /Viste salvate/ })).toContainText('Tutti i record')
})

test('dettaglio azienda: modifica, storico, contatto', async ({ page }) => {
  await login(page)
  // Azienda e contatto di prova: il test non tocca i record reali (e li elimina alla fine).
  const xsrf = decodeURIComponent((await page.evaluate(() => document.cookie)).split('; ').find((c) => c.startsWith('XSRF-TOKEN='))!.slice('XSRF-TOKEN='.length))
  const headers = { 'X-XSRF-TOKEN': xsrf }
  const suffisso = Math.random().toString(36).slice(2, 8).toUpperCase()
  const azienda = await (await page.request.post('/api/aziende', { headers, data: { campi: { ragioneSociale: `E2E dettaglio ${suffisso}`, qualifica: 'Da valutare' } } })).json()
  await page.request.post('/api/contatti', { headers, data: { aziendaId: azienda.id, campi: { nomeCompleto: `Referente ${suffisso}` } } })

  await page.goto(`/app/companies/${azienda.id}`)
  await expect(page.getByRole('tab', { name: 'Dati' })).toBeVisible()
  if (shots) await page.screenshot({ path: `${shots}/azienda.png` })
  await axe(page, 'dettaglio azienda')

  await page.getByRole('button', { name: 'Modifica' }).click()
  const nota = `Nota E2E ${suffisso}`
  await page.getByLabel('Note').fill(nota)
  await page.getByRole('button', { name: 'Salva', exact: true }).first().click()
  await expect(page.getByText('Azienda aggiornata')).toBeVisible()
  await expect(page.getByText('Azienda aggiornata')).toBeHidden({ timeout: 10_000 })

  await page.getByRole('tab', { name: 'Storico' }).click()
  await expect(page.getByRole('cell', { name: nota }).first()).toBeVisible()
  await axe(page, 'storico')

  await page.getByRole('tab', { name: /Contatti/ }).click()
  const link = page.locator('[role=tabpanel] tbody a').first()
  await expect(link).toBeVisible()
  await link.click()
  await expect(page.getByRole('tab', { name: 'Verifiche e LinkedIn' })).toBeVisible()
  if (shots) await page.screenshot({ path: `${shots}/contatto.png` })
  await axe(page, 'dettaglio contatto')

  await page.request.delete(`/api/aziende/${azienda.id}`, { headers })
})

test('pagine di amministrazione e impostazioni', async ({ page }) => {
  await login(page)
  for (const [url, titolo] of [
    ['/contacts', 'Contatti'],
    ['/setup/users', 'Utenti'],
    ['/setup/qualifications', 'Qualifiche'],
    ['/setup/object-manager', 'Object Manager'],
    ['/setup/fields', 'Aziende'],
    ['/setup/calculated-fields', 'Object Manager'],
    ['/setup/danger', 'Danger Zone'],
    ['/setup/translations', 'Traduzioni'],
    ['/setup/external-keys', 'Chiavi esterne'],
    ['/setup/account', 'Impostazioni'],
    ['/setup/linkedin', 'Impostazioni'],
  ] as const) {
    await page.goto(`/app${url}`)
    await expect(page.getByRole('heading', { name: titolo, level: 1 })).toBeVisible()
    await axe(page, url)
  }
})

test('arricchimenti: attività, proposte, impostazioni e job dal dettaglio', async ({ page }) => {
  await login(page)
  for (const [url, titolo] of [
    ['/guide', 'Guida alle funzioni'],
    ['/jobs', 'Jobs'],
    ['/suggestions', 'Proposte'],
    ['/setup/roles', 'Ruoli'],
    ['/setup/enrichments', 'Arricchimenti']
  ] as const) {
    await page.goto(`/app${url}`)
    await expect(page.getByRole('heading', { name: titolo, level: 1 })).toBeVisible()
    await axe(page, url)
  }
  // "Verifica sito" è sempre disponibile; quelli LinkedIn dipendono dal cookie li_at configurato.
  await page.goto('/app/companies')
  await page.locator('tbody tr').first().getByRole('link').click()
  await page.getByRole('button', { name: 'Arricchisci' }).click()
  await expect(page.getByRole('menuitem', { name: /Verifica sito/ })).toBeEnabled()
  await expect(page.getByRole('menuitem', { name: /Trova pagina LinkedIn/ })).toBeVisible()
  if (process.env.E2E_SHOTS) await page.screenshot({ path: `${process.env.E2E_SHOTS}/arricchisci.png` })
  await page.keyboard.press('Escape')
})

test('arricchimenti non bloccanti: più operazioni, pannello, avvisi e storico', async ({ page }) => {
  await login(page)
  // Un'azienda con sito e P.IVA, presa dalla lista
  await page.goto('/app/companies')
  await page.locator('tbody tr').nth(2).getByRole('link').click()
  await expect(page.getByRole('tab', { name: 'Dati' })).toBeVisible()

  // Prima operazione
  await page.getByRole('button', { name: 'Arricchisci' }).click()
  await page.getByRole('menuitem', { name: /Verifica sito/ }).click()
  // Il pulsante non si blocca: si lancia subito anche "Tutti"
  await expect(page.getByRole('button', { name: 'Arricchisci' })).toBeEnabled()
  await page.getByRole('button', { name: 'Arricchisci' }).click()
  await page.getByRole('menuitem', { name: /Tutti gli arricchimenti disponibili/ }).click()

  const pannello = page.getByRole('region', { name: /Arricchimenti/ })
  await expect(pannello).toBeVisible()
  await expect.poll(() => pannello.locator('li', { hasText: 'Verifica sito' }).count()).toBeGreaterThanOrEqual(2)
  if (process.env.E2E_SHOTS) await page.screenshot({ path: `${process.env.E2E_SHOTS}/pannello-in-corso.png` })

  // Entrambe concluse (esito o anomalia), con avviso a schermo
  // A fine operazione un avviso a schermo con il nome dell'arricchimento
  await expect(page.locator('[data-sonner-toast]', { hasText: /^Verifica sito/ }).first()).toBeVisible({ timeout: 60_000 })
  await expect(pannello.getByLabel(/^(In corso|In coda)$/)).toHaveCount(0, { timeout: 90_000 })
  // Il dettaglio dell'esito si apre dal chip
  await pannello.getByRole('button', { name: /Verifica sito/ }).first().click()
  await expect(page.getByRole('link', { name: /Apri job #/ })).toBeVisible()
  if (process.env.E2E_SHOTS) await page.screenshot({ path: `${process.env.E2E_SHOTS}/pannello-concluso.png` })

  await page.keyboard.press('Escape')
  // L'esito è nello storico del record
  await page.getByRole('tab', { name: 'Storico' }).click()
  await expect(page.getByRole('cell', { name: 'Arricchimento: Verifica sito' }).first()).toBeVisible()
  if (process.env.E2E_SHOTS) await page.screenshot({ path: `${process.env.E2E_SHOTS}/storico-eventi.png` })
  await axe(page, 'storico con eventi')
})

test('contatti: filtro per un campo dell\'azienda collegata', async ({ page }) => {
  await login(page)
  const cookie = (await page.evaluate(() => document.cookie)).split('; ').find((c) => c.startsWith('XSRF-TOKEN='))
  const xsrf = decodeURIComponent(cookie!.slice('XSRF-TOKEN='.length))
  const headers = { 'X-XSRF-TOKEN': xsrf }
  const suffisso = Math.random().toString(36).slice(2, 8).toUpperCase()
  const azienda = await (await page.request.post('/api/aziende', { headers, data: { campi: { ragioneSociale: `Filtro Azienda ${suffisso}` } } })).json()
  await page.request.post('/api/contatti', { headers, data: { aziendaId: azienda.id, campi: { nomeCompleto: `Prova ${suffisso}` } } })

  await page.goto('/app/contacts')
  await expect(page.locator('nav[aria-label="Paginazione"] p')).not.toHaveText('0 risultati', { timeout: 30_000 })
  await page.getByRole('button', { name: /Filtra/ }).click()
  // Il selettore del campo è già aperto: si cerca e si sceglie la voce.
  await page.getByPlaceholder('Cerca campo…').fill('azienda.ragioneSociale')
  await page.locator('[cmdk-item]:visible').first().click()
  await expect(page.getByRole('combobox', { name: 'Campo' })).toContainText('Ragione sociale (azienda)')
  await page.getByLabel('Valore').fill(suffisso)
  await page.getByRole('button', { name: 'Applica' }).click()

  await expect(page.locator('tbody tr')).toHaveCount(1)
  await expect(page.locator('tbody tr')).toContainText(suffisso)
  await page.keyboard.press('Escape')
  await page.keyboard.press('Escape')
  await expect(page.getByRole('combobox', { name: 'Campo' })).toHaveCount(0)
  await axe(page, 'contatti filtrati per campo azienda')

  await page.request.delete(`/api/aziende/${azienda.id}`, { headers })
})

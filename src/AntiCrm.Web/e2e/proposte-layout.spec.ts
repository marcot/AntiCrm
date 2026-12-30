import { expect, test } from '@playwright/test'
import type { Proposta } from '../src/features/arricchimento/api'
import { axe, login } from './helpers'

const nota =
  'Nota dimostrativa: la ragione sociale e la sede coincidono con il sito trovato, ma la partita IVA non è pubblicata. Verificare i dati prima di applicare la proposta. Fonte: https://azienda.example/contatti.\n' +
  'La pagina descrive attività di consulenza per imprese e riporta una sede operativa a Milano. '.repeat(8) +
  'Ultimo dettaglio della nota: la corrispondenza richiede una conferma manuale.'

const proposta: Proposta = {
  id: 1,
  entita: 'Azienda',
  entitaId: 1,
  aziendaId: 1,
  tipo: 'azienda.verifica-sito',
  campo: 'sitoWeb',
  valoreAttuale: null,
  valoreProposto: 'https://azienda.example',
  confidenza: 72,
  evidenze: nota,
  jobItemId: 1,
  jobId: 1,
  stato: 'InAttesa',
  creataIl: '2026-10-01T10:00:00Z',
  azienda: 'Azienda dimostrativa S.r.l.',
  aziendaCitta: 'Milano',
  aziendaProvincia: 'MI',
  contatto: null,
}

const proposte: Proposta[] = [
  proposta,
  {
    ...proposta,
    id: 2,
    entita: 'Contatto',
    entitaId: 2,
    contatto: 'Mario Rossi',
    azienda:
      'Società dimostrativa con una ragione sociale particolarmente lunga e articolata S.p.A.',
    aziendaCitta: 'Torino',
    aziendaProvincia: 'TO',
    evidenze: `Nota con un indirizzo lungo: https://azienda.example/${'percorso/'.repeat(30)}fine`,
  },
  { ...proposta, id: 3, evidenze: null, aziendaCitta: null, aziendaProvincia: null },
]

test.beforeEach(async ({ page }) => {
  await login(page)
  await page.route(/\/api\/proposte(?:\?.*)?$/, (route) =>
    route.fulfill({ json: { total: proposte.length, rows: proposte } })
  )
  await page.goto('/app/suggestions')
  await expect(page.getByRole('heading', { name: 'Proposte', exact: true })).toBeVisible()
  await expect(page.locator('tbody tr')).toHaveCount(3)
})

test('città e provincia sono visibili per Aziende e Contatti, senza valori mancanti a schermo', async ({ page }, info) => {
  for (const [nome, width] of [['desktop', 1440], ['medium', 1280], ['mobile', 390]] as const) {
    await page.setViewportSize({ width, height: nome === 'mobile' ? 844 : 960 })
    const record = page.locator('tbody tr').locator('td:first-child')
    await expect(record.nth(0).getByText('Milano (MI)', { exact: true })).toBeVisible()
    await expect(record.nth(1).getByRole('link', { name: 'Mario Rossi', exact: true })).toBeVisible()
    await expect(record.nth(1).getByText('Torino (TO)', { exact: true })).toBeVisible()
    await expect(record.nth(2)).not.toContainText(/Milano|Torino|undefined|null/)
    await expect(page.getByRole('button', { name: 'Aggiorna proposte', exact: true })).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
    if (process.env.E2E_CAPTURE_SUGGESTIONS) {
      await page.evaluate(() => document.fonts.ready)
      await page.screenshot({ path: info.outputPath(`${nome}.png`), fullPage: true, animations: 'disabled' })
    }
  }
})

test('Aggiorna ricarica le proposte mantenendo filtri e selezione e segnala il caricamento', async ({ page }) => {
  await page.getByRole('combobox', { name: 'Confidenza minima' }).click()
  await Promise.all([
    page.waitForResponse((r) => new URL(r.url()).pathname === '/api/proposte' && new URL(r.url()).searchParams.get('confMin') === '70'),
    page.getByRole('option', { name: '70+', exact: true }).click(),
  ])
  await page.getByRole('checkbox', { name: 'Seleziona proposta 1', exact: true }).check()
  const aggiorna = page.getByRole('button', { name: 'Aggiorna proposte', exact: true })
  await expect(aggiorna).toBeEnabled()
  let completa!: () => void
  const risposta = new Promise<void>((resolve) => { completa = resolve })
  const richieste: string[] = []
  await page.route(/\/api\/proposte(?:\?.*)?$/, async (route) => {
    richieste.push(new URL(route.request().url()).searchParams.get('confMin') ?? '')
    await risposta
    await route.fulfill({ json: { total: proposte.length, rows: proposte.map((p) => p.id === 1 ? { ...p, aziendaCitta: 'Bologna', aziendaProvincia: 'BO' } : p) } })
  })
  await aggiorna.click()
  await expect(aggiorna).toBeDisabled()
  await expect(aggiorna).toHaveAttribute('aria-busy', 'true')
  completa()
  await expect(page.locator('tbody tr').first().locator('td').first().getByText('Bologna (BO)', { exact: true })).toBeVisible()
  await expect(aggiorna).toBeEnabled()
  await expect(aggiorna).toHaveAttribute('aria-busy', 'false')
  await expect(page.getByRole('combobox', { name: 'Confidenza minima' })).toHaveText('70+')
  await expect(page.getByRole('checkbox', { name: 'Seleziona proposta 1', exact: true })).toBeChecked()
  expect(richieste).toEqual(['70'])
})

test('Aggiorna mostra un errore senza perdere le proposte già caricate', async ({ page }) => {
  await page.route(/\/api\/proposte(?:\?.*)?$/, (route) => route.fulfill({ status: 400, json: { message: 'Errore simulato' } }))
  const aggiorna = page.getByRole('button', { name: 'Aggiorna proposte', exact: true })
  await aggiorna.click()
  await expect(page.getByText('Impossibile aggiornare le proposte. Riprova.', { exact: true })).toBeVisible()
  await expect(page.locator('tbody tr')).toHaveCount(3)
  await expect(aggiorna).toBeEnabled()
})

test('la seconda colonna ha priorità sia nella tabella sia nel layout intermedio', async ({ page }) => {
  for (const width of [1440, 1280]) {
    await page.setViewportSize({ width, height: 960 })
    const celle = page.locator('tbody tr').first().locator('td')
    await expect.poll(async () => {
      const record = await celle.nth(0).boundingBox()
      const note = await celle.nth(1).boundingBox()
      return note!.width / record!.width
    }).toBeGreaterThan(1.9)
  }

  const anteprima = page.getByRole('button', { name: /^Leggi la nota completa:/ }).first()
  const testo = anteprima.locator('span').last()
  expect(await testo.evaluate((el) => el.scrollHeight > el.clientHeight)).toBe(true)
  await anteprima.hover()
  await expect(page.getByRole('tooltip')).toContainText('Ultimo dettaglio della nota')
  await page.keyboard.press('Escape')
  await expect(page.getByRole('tooltip')).toHaveCount(0)

  // Il tasto Tab raggiunge la nota dopo il collegamento al valore proposto.
  await page.locator('tbody tr').first().getByRole('link').last().focus()
  await page.keyboard.press('Tab')
  await expect(anteprima).toBeFocused()
  await expect(page.getByRole('tooltip')).toContainText('Ultimo dettaglio della nota')
  await page.keyboard.press('Escape')
  await page.keyboard.press('Enter')
  const notaCompleta = page.getByRole('dialog', { name: 'Leggi la nota completa' })
  await expect(notaCompleta).toContainText('Ultimo dettaglio della nota')
  await expect(notaCompleta.getByRole('link')).toHaveAttribute('href', 'https://azienda.example/contatti')
  await page.keyboard.press('Escape')
  await expect(notaCompleta).toHaveCount(0)
  await expect(anteprima).toBeFocused()
})

test.describe('mobile', () => {
  test.use({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true })

  test('la nota completa si apre al tocco senza sbordare', async ({ page }) => {
    const anteprime = page.getByRole('button', { name: /^Leggi la nota completa:/ })
    await expect(anteprime).toHaveCount(2)
    await anteprime.first().tap()
    const notaCompleta = page.getByRole('dialog', { name: 'Leggi la nota completa' })
    await expect(notaCompleta).toContainText('Ultimo dettaglio della nota')
    const box = await notaCompleta.boundingBox()
    expect(box!.x).toBeGreaterThanOrEqual(0)
    expect(box!.x + box!.width).toBeLessThanOrEqual(390)
    expect(box!.height).toBeLessThanOrEqual(844)
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
    // Axe deve leggere il contrasto finale, non l'opacità della transizione di apertura.
    await notaCompleta.evaluate(async (el) => {
      await Promise.all(el.getAnimations().map((animation) => animation.finished))
    })
    await notaCompleta.focus()
    await page.keyboard.press('End')
    await expect.poll(() => notaCompleta.evaluate((el) => el.scrollTop)).toBeGreaterThan(0)
    await axe(page, 'nota completa mobile')
  })
})

test('la lettura delle note non seleziona righe e le decisioni massive restano disponibili', async ({ page }) => {
  const anteprime = page.getByRole('button', { name: /^Leggi la nota completa:/ })
  await expect(anteprime).toHaveCount(2)
  await anteprime.first().click()
  await expect(page.getByRole('checkbox', { checked: true })).toHaveCount(0)
  await page.keyboard.press('Escape')
  await page.getByRole('checkbox', { name: 'Seleziona tutte', exact: true }).check()
  let richiesta: unknown
  await page.route('**/api/proposte/decidi', async (route) => {
    richiesta = route.request().postDataJSON()
    await route.fulfill({ json: { ok: 3, errori: [] } })
  })
  await page.getByRole('region', { name: 'Azioni sulle proposte selezionate' }).getByRole('button', { name: 'Rifiuta', exact: true }).click()
  await expect.poll(() => richiesta).toEqual({ ids: [1, 2, 3], azione: 'rifiuta' })
})

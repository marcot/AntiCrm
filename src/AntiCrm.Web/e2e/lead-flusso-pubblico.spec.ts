import { expect, test } from '@playwright/test'
import { axe, login } from './helpers'

/** La pagina pubblica dei moduli è servita dall'API (non dal dev server Vite, che inoltra solo /api). */
const apiUrl = process.env.E2E_API_URL ?? 'http://localhost:5080'

test('modulo web pubblico crea un Lead visibile nell’app autenticata', async ({ page }) => {
  await login(page)
  // page.request condivide i cookie di sessione del browser; il fixture request no.
  const request = page.request

  // Il modulo viene creato e pubblicato dall'amministratore con le API già usate dall'interfaccia.
  const slug = `e2e-${Date.now().toString(36)}`
  const xsrf = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? ''
  const headers = { 'X-XSRF-TOKEN': decodeURIComponent(xsrf) }
  const email = `${slug}@example.com`

  const creato = await request.post('/api/admin/moduli-web', {
    headers,
    data: {
      slug,
      nome: 'Richiesta demo E2E',
      attivo: true,
      configurazione: { campi: [{ chiave: 'email', obbligatorio: true }], mappature: { email: 'email' }, finalitaObbligatorie: [] },
      htmlTemplate: '',
      cssTemplate: '',
    },
  })
  expect(creato.ok(), await creato.text()).toBeTruthy()
  const id = (await creato.json()).id as number
  const pubblicato = await request.post(`/api/admin/moduli-web/${id}/pubblica`, { headers, data: {} })
  expect(pubblicato.ok(), await pubblicato.text()).toBeTruthy()

  // Flusso pubblico: un visitatore anonimo compila e invia il form.
  const visitatore = await page.context().browser()!.newContext()
  const pagina = await visitatore.newPage()
  await pagina.goto(`${apiUrl}/moduli-web/${slug}`)
  await pagina.getByLabel('Email').fill(email)
  await pagina.getByRole('button', { name: 'Invia' }).click()
  await expect(pagina.getByRole('heading', { name: 'Grazie', level: 1 })).toBeVisible()
  await visitatore.close()

  // Flusso autenticato: il Lead appare nella lista e la sua scheda si apre.
  await page.goto('/app/objects/lead')
  await expect(page.getByRole('heading', { name: 'Lead', level: 1 })).toBeVisible()
  await page.getByPlaceholder(/Cerca nome, email/).fill(email)
  await expect(page.getByText(email).first()).toBeVisible()
  await axe(page, 'lista lead dopo invio del modulo')

  // Pulizia: si elimina il modulo di prova e si anonimizza il Lead creato dal test.
  const lead = await request.get(`/api/leads?q=${encodeURIComponent(email)}`)
  const trovati = (await lead.json()) as { id: number }[]
  for (const x of trovati) await request.post(`/api/admin/sales/leads/${x.id}/anonimizza`, { headers, data: {} })
  await request.delete(`/api/admin/moduli-web/${id}`, { headers })
})

import { expect, test } from '@playwright/test'
import { login } from './helpers'

test('il refresh ricarica la vista corrente senza cambiarne la ricerca', async ({ page }) => {
  await login(page)
  for (const entita of ['aziende', 'contatti'] as const) {
    await page.goto(`/app/${entita}`)
    const ricerca = `e2e-refresh-${Date.now()}`
    await page.getByLabel(`Cerca ${entita}`).fill(ricerca)
    await expect(page.getByText('Nessun risultato con questi criteri')).toBeVisible()
    const prima = page.url()
    const aggiorna = page.getByRole('button', { name: 'Aggiorna vista corrente' })
    await expect(aggiorna).toBeEnabled()

    const risposta = page.waitForResponse((r) => new URL(r.url()).pathname === `/api/${entita}/query` && r.request().method() === 'POST')
    await aggiorna.click()
    const r = await risposta
    expect(r.ok()).toBe(true)
    expect(r.request().postDataJSON().q).toBe(ricerca)
    expect(page.url()).toBe(prima)
    await expect(aggiorna).toBeEnabled()
  }
})

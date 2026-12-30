import { expect, test } from '@playwright/test'
import { login } from './helpers'

test('prima e ultima pagina nelle griglie di aziende e contatti', async ({ page }) => {
  await login(page)
  for (const entita of ['aziende', 'contatti'] as const) {
    const richieste: number[] = []
    const url = `**/api/${entita}/query`
    await page.route(url, async (route) => {
      const query = route.request().postDataJSON()
      richieste.push(query.page)
      await route.fulfill({ json: {
        total: 125,
        rows: [{ id: query.page, version: 1, ragioneSociale: `Azienda ${query.page}`, nomeCompleto: `Contatto ${query.page}` }],
        columns: query.columns,
      } })
    })
    await page.goto(`/app/${entita}`)
    await expect(page.getByText('1 / 3', { exact: true })).toBeVisible()
    const prima = page.getByRole('button', { name: 'Prima pagina' })
    const ultima = page.getByRole('button', { name: 'Ultima pagina' })
    await expect(prima).toBeDisabled()
    await ultima.click()
    await expect(page.getByText('3 / 3', { exact: true })).toBeVisible()
    await expect.poll(() => richieste.at(-1)).toBe(3)
    await expect(ultima).toBeDisabled()
    await prima.click()
    await expect(page.getByText('1 / 3', { exact: true })).toBeVisible()
    expect(richieste[0]).toBe(1)
    await page.unroute(url)
  }
})

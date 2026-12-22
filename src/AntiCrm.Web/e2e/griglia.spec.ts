import { expect, test } from '@playwright/test'
import { axe, login } from './helpers'

test('la griglia scorre in orizzontale e resta nella finestra', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  await login(page)
  await page.goto('/app/companies?c=crmKey,ragioneSociale,partitaIva,qualifica,fatturato,sito,citta,provincia,numeroContatti,contattoPrincipale,contattoEmail,custom.descrizione_servizi,custom.competenze_data_database,updatedAt,createdAt')
  await page.locator('tbody tr').first().waitFor()
  const box = page.getByRole('region', { name: /Elenco aziende/ })
  const m = await box.evaluate((el) => ({ sw: el.scrollWidth, cw: el.clientWidth, bottom: el.getBoundingClientRect().bottom, vh: innerHeight }))
  expect(m.sw).toBeGreaterThan(m.cw)
  expect(m.bottom).toBeLessThanOrEqual(m.vh)
  await box.hover()
  await page.mouse.wheel(600, 0)
  await page.waitForTimeout(300)
  const left = await box.evaluate((el) => el.scrollLeft)
  expect(left).toBeGreaterThan(0)
  await page.screenshot({ path: `${process.env.E2E_SHOTS ?? 'test-results'}/griglia.png` })
  await axe(page, 'griglia')
})

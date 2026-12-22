import { expect, test } from '@playwright/test'
import { axe, login } from './helpers'

test('gestione Lead, Opportunità e pannello GDPR', async ({ page }) => {
  await login(page)
  await page.goto('/app/objects/lead')
  await expect(page.getByRole('heading', { name: 'Lead', level: 1 })).toBeVisible()
  await expect(page.getByPlaceholder(/Cerca nome, email/)).toBeVisible()
  await axe(page, 'lista lead')

  await page.goto('/app/objects/opportunita')
  await expect(page.getByRole('heading', { name: 'Opportunità', level: 1 })).toBeVisible()
  await axe(page, 'lista opportunità')

  // Le impostazioni sono in pagine separate: Lead Scoring, Moduli web e Consensi.
  await page.goto('/app/setup/lead')
  await expect(page.getByRole('heading', { name: 'Lead Scoring', level: 1, exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Regole di scoring', exact: true })).toBeVisible()
  await axe(page, 'amministrazione lead scoring')

  await page.goto('/app/setup/moduli-web')
  await expect(page.getByRole('heading', { name: 'Moduli web', exact: true })).toBeVisible()
  await axe(page, 'amministrazione moduli web')

  await page.goto('/app/setup/privacy-settings')
  await expect(page.getByRole('heading', { name: 'Consensi', level: 1, exact: true })).toBeVisible()
  await axe(page, 'amministrazione consensi')
})

import { expect, test } from '@playwright/test'
import { login } from './helpers'

test('il menu del profilo è nell’header, anche su schermi stretti', async ({
  page,
}) => {
  await login(page)

  for (const width of [1280, 390]) {
    await page.setViewportSize({ width, height: 800 })
    const menu = page.getByRole('button', { name: /^Menu utente:/ })
    await expect(menu).toHaveCount(1)
    await expect(
      page
        .locator('header')
        .first()
        .getByRole('button', { name: /^Menu utente:/ })
    ).toBeVisible()
    await expect(page.locator('[data-sidebar="footer"]')).toHaveCount(0)
    await menu.click()
    await expect(
      page.getByRole('menuitem', { name: 'Account e password' })
    ).toBeVisible()
    await expect(page.getByRole('menuitem', { name: 'Aspetto' })).toBeVisible()
    await expect(page.getByRole('menuitem', { name: 'Esci' })).toBeVisible()
    await page.keyboard.press('Escape')
    // Radix perde il click di riapertura finché l'animazione di chiusura non è
    // finita: prima del prossimo click il contenuto deve essere smontato.
    await expect(page.locator('[data-slot="dropdown-menu-content"]')).toHaveCount(0)
  }

  await page.getByRole('button', { name: /^Menu utente:/ }).click()
  await page.getByRole('menuitem', { name: 'Account e password' }).click()
  await expect(page).toHaveURL(/\/setup\/account$/)
  await expect(
    page
      .locator('header')
      .first()
      .getByRole('button', { name: /^Menu utente:/ })
  ).toBeVisible()
})

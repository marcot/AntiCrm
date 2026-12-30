import fs from 'node:fs'
import path from 'node:path'
import AxeBuilder from '@axe-core/playwright'
import { expect, type Page } from '@playwright/test'

/** Legge ADMIN_EMAIL / ADMIN_PASSWORD dall'ambiente o dal .env della radice del repository. */
export function credenziali() {
  const env = { ...process.env }
  const file = path.resolve(import.meta.dirname, '../../../.env')
  if (fs.existsSync(file))
    for (const line of fs.readFileSync(file, 'utf8').split('\n')) {
      const m = /^([A-Z_]+)=(.*)$/.exec(line.trim())
      if (m && !env[m[1]!]) env[m[1]!] = m[2]
    }
  if (!env.ADMIN_EMAIL || !env.ADMIN_PASSWORD) throw new Error('ADMIN_EMAIL e ADMIN_PASSWORD mancanti')
  return { email: env.ADMIN_EMAIL, password: env.ADMIN_PASSWORD }
}

export async function login(page: Page) {
  const { email, password } = credenziali()
  await page.goto('/app/sign-in')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Accedi' }).click()
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Ciao')
}

/** Nessuna violazione axe "serious" o "critical" (PRD §8.7). */
export async function axe(page: Page, nome: string) {
  const r = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa']).analyze()
  const gravi = r.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')
  if (gravi.length)
    console.log(`axe ${nome}:\n` + gravi.map((v) => `- ${v.id} (${v.impact}): ${v.help}\n  ${v.nodes.slice(0, 3).map((n) => n.target.join(' ')).join('\n  ')}`).join('\n'))
  expect(gravi.map((v) => v.id), `violazioni axe su ${nome}`).toEqual([])
}

export function fileReale() {
  let dir = path.resolve(import.meta.dirname)
  while (dir !== path.dirname(dir)) {
    const f = fs.readdirSync(dir).find((x) => /^FINALE-.*\.xlsx$/.test(x))
    if (f) return path.join(dir, f)
    dir = path.dirname(dir)
  }
  return null
}

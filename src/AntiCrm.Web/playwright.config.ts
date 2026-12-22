import { defineConfig } from '@playwright/test'

/** E2E contro l'app in esecuzione (API su :5080, Vite su :5173). Credenziali e file da variabili d'ambiente. */
export default defineConfig({
  testDir: './e2e',
  timeout: 180_000,
  fullyParallel: false,
  workers: 1,
  reporter: [['list']],
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:5173',
    locale: 'it-IT',
    timezoneId: 'Europe/Rome',
    acceptDownloads: true,
    screenshot: 'only-on-failure',
    trace: 'retain-on-failure',
  },
})

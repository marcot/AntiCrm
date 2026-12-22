/// <reference types="vitest/config" />
import path from 'path'
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { tanstackRouter } from '@tanstack/router-plugin/vite'
import { playwright } from '@vitest/browser-playwright'
import { execSync } from 'node:child_process'
import { configDefaults } from 'vitest/config'

/**
 * Versione mostrata nella sidebar: commit breve e data della build. Nel container il commit arriva dal build arg
 * SOURCE_COMMIT (Coolify lo passa con «Include Source Commit in Build»); in locale si legge da git. Senza commit
 * resta la sola data.
 */
function rilascio() {
  const daBuild = process.env.SOURCE_COMMIT?.trim()
  let commit = daBuild && daBuild !== 'HEAD' ? daBuild.slice(0, 7) : ''
  if (!commit)
    try {
      commit = execSync('git rev-parse --short=7 HEAD', {
        stdio: ['ignore', 'pipe', 'ignore'],
      })
        .toString()
        .trim()
    } catch {
      commit = ''
    }
  return { commit, data: new Date().toISOString() }
}

// https://vite.dev/config/
// L'app vive sotto /app: il sito pubblico statico occupa la radice. `base` vale sia in sviluppo sia nella build.
export default defineConfig({
  base: '/app/',
  define: {
    __APP_RELEASE__: JSON.stringify(rilascio()),
  },
  plugins: [
    tanstackRouter({
      target: 'react',
      autoCodeSplitting: true,
    }),
    react(),
    tailwindcss(),
  ],
  server: {
    port: 5173,
    // La pagina Guida importa la sezione del README, che sta fuori dalla cartella del progetto web.
    fs: { allow: ['../../..'] },
    proxy: {
      '/api': { target: 'http://localhost:5080', changeOrigin: false },
    },
  },
  build: {
    outDir: '../AntiCrm.Api/wwwroot/app',
    emptyOutDir: true,
  },
  optimizeDeps: {
    // fsevents is an optional native macOS watcher dependency and cannot be bundled by Rolldown.
    exclude: ['fsevents'],
  },
  resolve: {
    alias: {
      '@': path.resolve(import.meta.dirname, './src'),
    },
  },
  test: {
    silent: 'passed-only',
    unstubEnvs: true,
    exclude: [...configDefaults.exclude, 'e2e/**'],
    browser: {
      enabled: true,
      provider: playwright(),
      instances: [{ browser: 'chromium' }],
    },
    coverage: {
      // include: ['src/**/*.{js,jsx,ts,tsx}'], // Uncomment to expand the report to all src/**/* so untested modules appear as 0% coverage.
      exclude: [
        'src/components/ui/**',
        'src/assets/**',
        'src/tanstack-table.d.ts',
        'src/routeTree.gen.ts',
        'src/test-utils/**',
        'src/routes/**',
      ],
    },
  },
})

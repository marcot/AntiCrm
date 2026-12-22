import { defineConfig } from 'astro/config'

// Sito pubblico statico: vive a `/`, l'app a `/app`, l'API a `/api`.
// In sviluppo (`npm run dev`, porta 4321) le rotte dell'app e dell'API si inoltrano ai rispettivi server.
export default defineConfig({
  site: process.env.SITE_URL ?? 'https://example.com',
  output: 'static',
  trailingSlash: 'always',
  build: { format: 'directory' },
  devToolbar: { enabled: false },
  server: { port: 4321 },
  vite: {
    server: {
      proxy: {
        '/api': { target: 'http://localhost:5080', changeOrigin: false },
        '/app': { target: 'http://localhost:5173', changeOrigin: false },
      },
    },
  },
})

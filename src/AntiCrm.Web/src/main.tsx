import { StrictMode } from 'react'
import ReactDOM from 'react-dom/client'
import { AxiosError, isCancel } from 'axios'
import {
  MutationCache,
  QueryCache,
  QueryClient,
  QueryClientProvider,
} from '@tanstack/react-query'
import { RouterProvider, createRouter } from '@tanstack/react-router'
import { toast } from 'sonner'
import { errorMessage } from '@/lib/api'
import { appBasepath } from '@/lib/record-routes'
import { AccessibilityProvider } from './context/accessibility-provider'
import { DirectionProvider } from './context/direction-provider'
import { FontProvider } from './context/font-provider'
import { ThemeProvider } from './context/theme-provider'
import { I18nProvider } from './i18n/provider'
import { runtimeT } from './i18n/runtime'
import { routeTree } from './routeTree.gen'
import './styles/index.css'

// Dopo un deploy una scheda aperta chiede i file delle pagine della versione precedente, che non esistono più:
// si ricarica una volta per prendere la versione nuova (il flag evita un ciclo se il file manca davvero).
window.addEventListener('vite:preloadError', (event) => {
  try {
    if (sessionStorage.getItem('ricaricato-per-deploy')) return
    sessionStorage.setItem('ricaricato-per-deploy', '1')
  } catch {
    return
  }
  event.preventDefault()
  window.location.reload()
})
window.addEventListener('load', () => {
  setTimeout(() => {
    try {
      sessionStorage.removeItem('ricaricato-per-deploy')
    } catch {
      /* storage non disponibile */
    }
  }, 10_000)
})

function sessioneScaduta(error: unknown) {
  if (
    error instanceof AxiosError &&
    error.response?.status === 401 &&
    !error.config?.url?.startsWith('/auth/')
  ) {
    queryClient.setQueryData(['me'], null)
    toast.error(runtimeT('errors.sessionExpired'))
    router.navigate({
      to: '/sign-in',
      // Il percorso del router, senza il prefisso /app: quello della cronologia lo conterrebbe due volte.
      search: { redirect: router.state.location.href },
    })
    return true
  }
  return false
}

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      retry: (failureCount, error) =>
        failureCount < 2 &&
        !(
          error instanceof AxiosError &&
          [400, 401, 403, 404].includes(error.response?.status ?? 0)
        ),
      refetchOnWindowFocus: false,
      staleTime: 10_000,
    },
  },
  queryCache: new QueryCache({
    onError: (error) => {
      sessioneScaduta(error)
    },
  }),
  mutationCache: new MutationCache({
    onError: (error, _v, _c, mutation) => {
      if (sessioneScaduta(error)) return
      // Un'attesa annullata dall'utente non è un errore.
      if (isCancel(error)) return
      // Le mutazioni con onError proprio gestiscono da sé il messaggio
      if (!mutation.options.onError) toast.error(errorMessage(error))
    },
  }),
})

// Il prefisso del router arriva dal base pubblico di Vite, condiviso anche dagli href in nuova finestra.
const router = createRouter({
  routeTree,
  basepath: appBasepath,
  context: { queryClient },
  defaultPreload: 'intent',
  defaultPreloadStaleTime: 0,
})

declare module '@tanstack/react-router' {
  interface Register {
    router: typeof router
  }
}

const rootElement = document.getElementById('root')!
if (!rootElement.innerHTML) {
  ReactDOM.createRoot(rootElement).render(
    <StrictMode>
      <QueryClientProvider client={queryClient}>
        <I18nProvider>
          <AccessibilityProvider>
            <ThemeProvider>
              <FontProvider>
                <DirectionProvider>
                  <RouterProvider router={router} />
                </DirectionProvider>
              </FontProvider>
            </ThemeProvider>
          </AccessibilityProvider>
        </I18nProvider>
      </QueryClientProvider>
    </StrictMode>
  )
}

import { queryOptions, useQuery } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { api, refreshCsrf, type Me } from '@/lib/api'

/** Utente corrente: null se non autenticato. La sessione è nel cookie HttpOnly, qui c'è solo il profilo. */
export const meQuery = queryOptions({
  queryKey: ['me'],
  queryFn: async (): Promise<Me | null> => {
    try {
      const { data } = await api.get<Me>('/auth/me')
      return data
    } catch {
      return null
    }
  },
  staleTime: 60_000,
})

export function useMe() {
  return useQuery(meQuery).data ?? null
}

/**
 * Avvio e ritorno dall'impersonazione. Il server cambia sessione: si ricarica l'app da zero, così lingua,
 * cache e pagine non mescolano dati e preferenze dell'utente precedente. Il token antiforgery si rinfresca al ricaricamento.
 */
export function useImpersonazione() {
  const cambiaSessione = async (url: string) => {
    await api.post<Me>(url)
    await refreshCsrf()
    window.location.assign('/app/')
  }
  return {
    avvia: (id: string) => cambiaSessione(`/auth/impersona/${id}`),
    termina: () => cambiaSessione('/auth/impersona/termina'),
  }
}

type UtenteLookup = { id: string; nome: string }

/** Nomi degli utenti per mostrare chi ha inserito/aggiornato un record. */
export function useUtenti() {
  const { t } = useI18n()
  const { data } = useQuery({
    queryKey: ['users', 'lookup'],
    queryFn: async () => (await api.get<UtenteLookup[]>('/users/lookup')).data,
    staleTime: 5 * 60_000,
  })
  const map = new Map((data ?? []).map((u) => [u.id, u.nome]))
  return {
    lista: data ?? [],
    nome: (id: unknown) =>
      typeof id === 'string'
        ? id === 'system'
          ? t('common.system')
          : (map.get(id) ?? id)
        : '',
  }
}

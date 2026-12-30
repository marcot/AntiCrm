import { useCallback, useSyncExternalStore } from 'react'
import { useQuery, keepPreviousData } from '@tanstack/react-query'
import { api, type QueryResult } from '@/lib/api'
import { useMe } from '@/stores/auth-store'
import {
  sidebarData,
  setupData,
  userSettingsData,
} from '@/components/layout/data/sidebar-data'

export type VoceStorico = { q: string; at: number }

const MAX_STORICO = 12
const PREFISSO_CHIAVE = 'anticrm.ricerche'

// Lo storico vive nel browser (preferenza per utente): non è dato di business, quindi non passa dal server.
const ascoltatori = new Set<() => void>()

function chiaveStorico(utente: string | undefined) {
  return `${PREFISSO_CHIAVE}.${utente ?? 'anonimo'}`
}

function leggiGrezzo(chiave: string): string {
  try {
    return localStorage.getItem(chiave) ?? '[]'
  } catch {
    return '[]'
  }
}

function scriviGrezzo(chiave: string, voci: VoceStorico[]) {
  try {
    localStorage.setItem(chiave, JSON.stringify(voci))
  } catch {
    // Storage negato o pieno: lo storico non è essenziale, la ricerca funziona comunque.
  }
  ascoltatori.forEach((f) => f())
}

function parseStorico(grezzo: string): VoceStorico[] {
  try {
    const v: unknown = JSON.parse(grezzo)
    if (!Array.isArray(v)) return []
    return v
      .filter(
        (x): x is VoceStorico =>
          typeof x?.q === 'string' && typeof x?.at === 'number'
      )
      .slice(0, MAX_STORICO)
  } catch {
    return []
  }
}

function sottoscrivi(f: () => void) {
  ascoltatori.add(f)
  return () => ascoltatori.delete(f)
}

/** Ricerche recenti dell'utente corrente. Più componenti (⌘K e pagina) restano allineati tramite lo stesso store. */
export function useStoricoRicerche(utente: string | undefined) {
  const chiave = chiaveStorico(utente)
  const grezzo = useSyncExternalStore(
    sottoscrivi,
    () => leggiGrezzo(chiave),
    () => '[]'
  )
  const voci = parseStorico(grezzo)

  const aggiungi = useCallback(
    (q: string) => {
      const pulito = q.trim().replace(/\s+/g, ' ')
      if (pulito.length < 2) return
      const attuali = parseStorico(leggiGrezzo(chiave))
      const prossime = [
        { q: pulito, at: Date.now() },
        ...attuali.filter((v) => v.q.toLowerCase() !== pulito.toLowerCase()),
      ].slice(0, MAX_STORICO)
      scriviGrezzo(chiave, prossime)
    },
    [chiave]
  )

  const rimuovi = useCallback(
    (q: string) => {
      scriviGrezzo(
        chiave,
        parseStorico(leggiGrezzo(chiave)).filter((v) => v.q !== q)
      )
    },
    [chiave]
  )

  const svuota = useCallback(() => scriviGrezzo(chiave, []), [chiave])

  return { voci, aggiungi, rimuovi, svuota }
}

export type RigaAzienda = {
  id: number
  ragioneSociale: string
  partitaIva?: string | null
  citta?: string | null
  contattoPrincipale?: string | null
  contattoPrincipaleId?: number | null
}
export type RigaContatto = {
  id: number
  nomeCompleto: string
  'azienda.ragioneSociale'?: string | null
  'azienda.id'?: number | null
}
export type RigaOggetto = {
  id: number
  titolo: string
  tipo: number
  name: string
  plurale: string
}

export type GruppoOggetti = {
  tipo: number
  name: string
  plurale: string
  righe: RigaOggetto[]
}

/** Voce della Lista di esclusione trovata dalla ricerca: la chiave è visibile solo all'Admin. */
export type RigaEsclusione = {
  id: number
  motivo: string
  valore?: string | null
  note?: string | null
  collegato?: string | null
  nome?: string | null
}

/** Email in «Email escluse» (solo Admin): l'indirizzo, il contatto e l'azienda a cui era collegata. */
export type RigaEmailEsclusa = {
  id: number
  email: string
  contattoNome?: string | null
  contattoCognome?: string | null
  azienda?: string | null
}

export type RisultatiRicerca = {
  aziende: { totale: number; righe: RigaAzienda[] }
  contatti: { totale: number; righe: RigaContatto[] }
  oggetti: GruppoOggetti[]
  esclusioni: { totale: number; righe: RigaEsclusione[] }
  emailEscluse: { totale: number; righe: RigaEmailEsclusa[] }
}

/**
 * Risultati di Aziende, Contatti e record degli oggetti custom per il testo `q`.
 * `pageSize` limita le righe per gruppo (il dialogo ⌘K ne mostra poche, la pagina di ricerca di più).
 */
export function useRisultatiRicerca(q: string, pageSize: number) {
  // Le email escluse le legge solo l'Admin: per gli altri la ricerca non le chiede.
  const admin = !!useMe()?.isAdmin
  return useQuery({
    queryKey: ['ricerca-rapida', q, pageSize, admin],
    enabled: q.length >= 2,
    placeholderData: keepPreviousData,
    queryFn: async (): Promise<RisultatiRicerca> => {
      const [a, c, o, e, m] = await Promise.all([
        api.post<QueryResult>('/aziende/query', {
          q,
          pageSize,
          columns: [
            'ragioneSociale',
            'partitaIva',
            'citta',
            'contattoPrincipale',
            'contattoPrincipaleId',
          ],
        }),
        api.post<QueryResult>('/contatti/query', {
          q,
          pageSize,
          columns: ['nomeCompleto', 'azienda.ragioneSociale', 'azienda.id'],
        }),
        api.get<RigaOggetto[]>('/oggetti/ricerca', { params: { q } }),
        api.get<RigaEsclusione[]>('/black-list', { params: { stato: 'attive', q } }),
        admin
          ? api
              .get<{ totale: number; righe: RigaEmailEsclusa[] }>(
                '/admin/esclusioni-email',
                { params: { q, pageSize } }
              )
              .then((r) => r.data)
              // Un errore su questa lista non deve togliere gli altri risultati.
              .catch(() => ({ totale: 0, righe: [] }))
          : Promise.resolve({ totale: 0, righe: [] }),
      ])
      const perTipo = new Map<number, GruppoOggetti>()
      for (const r of o.data) {
        const g = perTipo.get(r.tipo) ?? {
          tipo: r.tipo,
          name: r.name,
          plurale: r.plurale,
          righe: [],
        }
        g.righe.push(r)
        perTipo.set(r.tipo, g)
      }
      return {
        aziende: {
          totale: a.data.total,
          righe: a.data.rows as unknown as RigaAzienda[],
        },
        contatti: {
          totale: c.data.total,
          righe: c.data.rows as unknown as RigaContatto[],
        },
        oggetti: [...perTipo.values()],
        esclusioni: {
          totale: e.data.length,
          righe: e.data.slice(0, pageSize),
        },
        emailEscluse: m,
      }
    },
  })
}

export type VocePagina = { title: string; url: string }

/** Pagine dell'applicazione il cui titolo contiene `q`, già tradotte e filtrate per ruolo. */
export function cercaPagine(
  q: string,
  isAdmin: boolean,
  traduci: (chiave: string) => string,
  limite = 8
): VocePagina[] {
  const testo = q.trim().toLowerCase()
  if (testo.length < 2) return []
  const gruppi = [
    ...sidebarData.navGroups,
    ...setupData.navGroups,
    ...userSettingsData.navGroups,
  ].filter((g) => !g.soloAdmin || isAdmin)
  const trovate = new Map<string, VocePagina>()
  for (const g of gruppi) {
    for (const item of g.items) {
      if ('soloAdmin' in item && item.soloAdmin && !isAdmin) continue
      for (const voce of item.url ? [item] : (item.items ?? [])) {
        if (!voce.url || trovate.has(voce.url)) continue
        const titolo = voce.titleKey ? traduci(voce.titleKey) : voce.title
        if (titolo.toLowerCase().includes(testo))
          trovate.set(voce.url, { title: titolo, url: voce.url })
      }
    }
  }
  return [...trovate.values()].slice(0, limite)
}

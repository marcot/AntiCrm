import { useEffect, useMemo, useSyncExternalStore } from 'react'
import { useRouterState } from '@tanstack/react-router'
import { useMe } from '@/stores/auth-store'

// Le pagine visitate vivono nel browser (preferenza per utente): non sono dato di business, quindi non passano dal server.
const PREFISSO = 'anticrm.pagine-recenti'
const MASSIMO = 3 // la pagina corrente + le due precedenti
const TITOLO_PREDEFINITO = 'anticrm'

export type PaginaVisitata = {
  pathname: string
  search: Record<string, unknown>
  searchStr: string
  /** Titolo letto dalla scheda del browser, quando la pagina ne imposta uno (per esempio il nome di un report). */
  titolo?: string
}

export const chiavePagina = (p: Pick<PaginaVisitata, 'pathname' | 'searchStr'>) => p.pathname + p.searchStr

const ascoltatori = new Set<() => void>()
const chiaveStorage = (utente: string | undefined) => `${PREFISSO}.${utente ?? 'anonimo'}`

function leggiGrezzo(utente: string | undefined) {
  try {
    return localStorage.getItem(chiaveStorage(utente)) ?? '[]'
  } catch {
    return '[]'
  }
}

function parse(grezzo: string): PaginaVisitata[] {
  try {
    const dati = JSON.parse(grezzo)
    return Array.isArray(dati) ? dati.filter((p) => typeof p?.pathname === 'string') : []
  } catch {
    return []
  }
}

function scrivi(utente: string | undefined, pagine: PaginaVisitata[]) {
  try {
    localStorage.setItem(chiaveStorage(utente), JSON.stringify(pagine))
  } catch {
    // Storage negato o pieno: la barra delle pagine recenti non è essenziale.
  }
  ascoltatori.forEach((f) => f())
}

/** Porta la pagina in testa all'elenco (senza duplicati) e tiene solo le ultime. */
export function registraPagina(utente: string | undefined, pagina: PaginaVisitata) {
  const attuali = parse(leggiGrezzo(utente))
  const precedente = attuali.find((p) => chiavePagina(p) === chiavePagina(pagina))
  const nuova = { ...pagina, titolo: pagina.titolo ?? precedente?.titolo }
  if (attuali[0] && chiavePagina(attuali[0]) === chiavePagina(nuova) && attuali[0].titolo === nuova.titolo) return
  scrivi(utente, [nuova, ...attuali.filter((p) => chiavePagina(p) !== chiavePagina(nuova))].slice(0, MASSIMO))
}

function titoloDaScheda() {
  const t = document.title.replace(/^AntiCRM\s*-\s*/i, '').trim()
  return t && t.toLowerCase() !== TITOLO_PREDEFINITO ? t : undefined
}

/** Registra ogni pagina visitata nell'area autenticata, aggiornandone il titolo quando la pagina lo imposta. */
export function useRegistraPagine() {
  const me = useMe()
  const utente = me?.id
  const location = useRouterState({ select: (s) => s.location })
  const { pathname, searchStr } = location
  const search = location.search as Record<string, unknown>

  useEffect(() => {
    registraPagina(utente, { pathname, search, searchStr })
    // Il titolo può arrivare dopo il caricamento dei dati (nome del report, dell'azienda…): si segue la scheda del browser.
    const el = document.querySelector('title')
    if (!el) return
    const aggiorna = () => {
      const titolo = titoloDaScheda()
      if (titolo) registraPagina(utente, { pathname, search, searchStr, titolo })
    }
    aggiorna()
    const osservatore = new MutationObserver(aggiorna)
    osservatore.observe(el, { childList: true, characterData: true, subtree: true })
    return () => osservatore.disconnect()
    // eslint-disable-next-line react-hooks/exhaustive-deps -- `search` è rappresentato da `searchStr`
  }, [utente, pathname, searchStr])
}

export function usePagineSalvate(utente: string | undefined) {
  const grezzo = useSyncExternalStore(
    (cb) => {
      ascoltatori.add(cb)
      return () => ascoltatori.delete(cb)
    },
    () => leggiGrezzo(utente),
    () => '[]'
  )
  return useMemo(() => parse(grezzo), [grezzo])
}

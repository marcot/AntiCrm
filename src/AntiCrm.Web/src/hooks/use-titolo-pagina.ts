import { useEffect } from 'react'

/**
 * Imposta il titolo della scheda del browser su «AntiCRM - <titolo>» mentre la pagina è montata.
 * Senza titolo non cambia nulla; all'uscita o al cambio torna quello precedente.
 */
export function useTitoloPagina(titolo: string | undefined) {
  useEffect(() => {
    if (!titolo) return
    const precedente = document.title
    document.title = `AntiCRM - ${titolo}`
    return () => {
      document.title = precedente
    }
  }, [titolo])
}

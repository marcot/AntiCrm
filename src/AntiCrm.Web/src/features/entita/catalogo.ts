import { useQuery } from '@tanstack/react-query'
import { api, type Colonna, type Entita, type Qualifica } from '@/lib/api'

export function useCatalogo(entita: Entita) {
  return useQuery({
    queryKey: ['catalogo', entita],
    queryFn: async () => (await api.get<Colonna[]>(`/catalogo/${entita}`)).data,
    staleTime: 60_000,
  })
}

export function useQualifiche() {
  return useQuery({
    queryKey: ['qualifiche'],
    queryFn: async () => (await api.get<Qualifica[]>('/qualifiche')).data,
    staleTime: 60_000,
  })
}

/** Classi con contrasto AA in entrambi i temi; il testo della qualifica è sempre visibile (il colore non è l'unica informazione). */
export const coloriQualifica: Record<string, string> = {
  slate: 'bg-slate-100 text-slate-800 border-slate-300 dark:bg-slate-800 dark:text-slate-100 dark:border-slate-600',
  amber: 'bg-amber-100 text-amber-900 border-amber-300 dark:bg-amber-900/60 dark:text-amber-100 dark:border-amber-700',
  sky: 'bg-sky-100 text-sky-900 border-sky-300 dark:bg-sky-900/60 dark:text-sky-100 dark:border-sky-700',
  blue: 'bg-blue-100 text-blue-900 border-blue-300 dark:bg-blue-900/60 dark:text-blue-100 dark:border-blue-700',
  green: 'bg-green-100 text-green-900 border-green-300 dark:bg-green-900/60 dark:text-green-100 dark:border-green-700',
  red: 'bg-red-100 text-red-900 border-red-300 dark:bg-red-900/60 dark:text-red-100 dark:border-red-700',
  violet: 'bg-violet-100 text-violet-900 border-violet-300 dark:bg-violet-900/60 dark:text-violet-100 dark:border-violet-700',
  orange: 'bg-orange-100 text-orange-900 border-orange-300 dark:bg-orange-900/60 dark:text-orange-100 dark:border-orange-700',
  teal: 'bg-teal-100 text-teal-900 border-teal-300 dark:bg-teal-900/60 dark:text-teal-100 dark:border-teal-700',
  pink: 'bg-pink-100 text-pink-900 border-pink-300 dark:bg-pink-900/60 dark:text-pink-100 dark:border-pink-700',
}

/**
 * Colori di evidenza dei campi: più saturi di quelli delle qualifiche, con contrasto AA sia sul tema chiaro sia su quello scuro.
 * Testo scuro su fondo acceso nel tema chiaro, testo chiaro su fondo intenso nel tema scuro.
 */
export const coloriEvidenza: Record<string, string> = {
  slate: 'bg-slate-300 text-slate-950 border-slate-500 dark:bg-slate-700 dark:text-slate-50 dark:border-slate-400',
  amber: 'bg-amber-300 text-amber-950 border-amber-600 dark:bg-amber-700 dark:text-amber-50 dark:border-amber-400',
  sky: 'bg-sky-300 text-sky-950 border-sky-600 dark:bg-sky-800 dark:text-sky-50 dark:border-sky-400',
  blue: 'bg-blue-300 text-blue-950 border-blue-600 dark:bg-blue-800 dark:text-blue-50 dark:border-blue-400',
  green: 'bg-green-300 text-green-950 border-green-600 dark:bg-green-800 dark:text-green-50 dark:border-green-400',
  red: 'bg-red-300 text-red-950 border-red-600 dark:bg-red-800 dark:text-red-50 dark:border-red-400',
  violet: 'bg-violet-300 text-violet-950 border-violet-600 dark:bg-violet-800 dark:text-violet-50 dark:border-violet-400',
  orange: 'bg-orange-300 text-orange-950 border-orange-600 dark:bg-orange-700 dark:text-orange-50 dark:border-orange-400',
  teal: 'bg-teal-300 text-teal-950 border-teal-600 dark:bg-teal-800 dark:text-teal-50 dark:border-teal-400',
  pink: 'bg-pink-300 text-pink-950 border-pink-600 dark:bg-pink-800 dark:text-pink-50 dark:border-pink-400',
}

/** Tinta morbida per colorare l'intero campo (etichetta e valore) nella scheda e nel form. */
export const sfondiCampo: Record<string, string> = {
  slate: 'border-slate-400 bg-slate-100 dark:border-slate-500 dark:bg-slate-950/60',
  amber: 'border-amber-400 bg-amber-100 dark:border-amber-500 dark:bg-amber-950/60',
  sky: 'border-sky-400 bg-sky-100 dark:border-sky-500 dark:bg-sky-950/60',
  blue: 'border-blue-400 bg-blue-100 dark:border-blue-500 dark:bg-blue-950/60',
  green: 'border-green-400 bg-green-100 dark:border-green-500 dark:bg-green-950/60',
  red: 'border-red-400 bg-red-100 dark:border-red-500 dark:bg-red-950/60',
  violet: 'border-violet-400 bg-violet-100 dark:border-violet-500 dark:bg-violet-950/60',
  orange: 'border-orange-400 bg-orange-100 dark:border-orange-500 dark:bg-orange-950/60',
  teal: 'border-teal-400 bg-teal-100 dark:border-teal-500 dark:bg-teal-950/60',
  pink: 'border-pink-400 bg-pink-100 dark:border-pink-500 dark:bg-pink-950/60',
}

export const nomiColori: Record<string, string> = {
  slate: 'Grigio', amber: 'Ambra', sky: 'Celeste', blue: 'Blu', green: 'Verde',
  red: 'Rosso', violet: 'Viola', orange: 'Arancio', teal: 'Verde acqua', pink: 'Rosa',
}

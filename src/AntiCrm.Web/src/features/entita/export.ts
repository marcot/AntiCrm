import { api, entitaPath, type Entita, type EntityQuery } from '@/lib/api'

/** Scarica l'export (tutte le righe della query, colonne visibili). */
export async function scaricaExport(entita: Entita, formato: 'csv' | 'xlsx', query: EntityQuery, vistaId?: number) {
  const r = await api.post(`/${entitaPath(entita)}/export`, { query: { ...query, page: 1 }, vistaId }, { params: { format: formato }, responseType: 'blob' })
  const cd = String(r.headers['content-disposition'] ?? '')
  const m = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(cd)
  const nome = decodeURIComponent(m?.[1] ?? m?.[2] ?? `export.${formato}`)
  scaricaBlob(r.data as Blob, nome)
}

export function scaricaBlob(blob: Blob, nome: string) {
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = nome
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

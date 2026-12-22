import type { DefRelazione, Oggetto } from '@/features/oggetti/api'
import type { Join, Nodo } from './api'

/** Nome leggibile di un'origine del report: «Azienda», «Contatto» o il nome dell'oggetto. */
export const nodeOption = (
  n: Nodo,
  objects: Oggetto[],
  t: (key: string, variables?: Record<string, string | number>) => string
) =>
  n.tipo === 'azienda'
    ? t('report.originCompany')
    : n.tipo === 'contatto'
      ? t('report.originContact')
      : (objects.find((o) => o.id === n.oggettoId)?.nome ??
        t('report.objectNumber', { id: n.oggettoId ?? '' }))

/** Le istanze del report («radice» e i join), ognuna con il nodo a cui si riferisce. */
export function nodiDefinizione(
  radice: Nodo,
  joins: Join[],
  relations: DefRelazione[]
): { id: string; node: Nodo }[] {
  const nodes: { id: string; node: Nodo }[] = [{ id: 'radice', node: radice }]
  for (const join of joins) {
    const parent = nodes.find((n) => n.id === join.da)?.node
    if (!parent) continue
    const def = relations.find((r) => r.id === join.relazioneId)
    const node = def
      ? join.inversa
        ? { tipo: def.sorgenteTipo, oggettoId: def.sorgenteOggettoId }
        : { tipo: def.destinazioneTipo, oggettoId: def.destinazioneOggettoId }
      : {
          tipo: join.core === 'azienda' ? 'azienda' : 'contatto',
          oggettoId: null,
        }
    nodes.push({ id: join.id, node })
  }
  return nodes
}

import { cn } from '@/lib/utils'
import { coloriQualifica, useQualifiche } from './catalogo'

export function QualificaBadge({ nome, className }: { nome: string | null | undefined; className?: string }) {
  const { data } = useQualifiche()
  if (!nome) return null
  const colore = data?.find((q) => q.nome === nome)?.colore ?? 'slate'
  return (
    <span className={cn('inline-flex items-center rounded-md border px-2 py-0.5 font-medium whitespace-nowrap', coloriQualifica[colore] ?? coloriQualifica.slate, className)}>
      {nome}
    </span>
  )
}

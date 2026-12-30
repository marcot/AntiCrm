import { createFileRoute } from '@tanstack/react-router'
import { CestinoPage } from '@/features/cestino/pagina'

export const Route = createFileRoute('/_authenticated/cestino')({
  component: CestinoPage,
})

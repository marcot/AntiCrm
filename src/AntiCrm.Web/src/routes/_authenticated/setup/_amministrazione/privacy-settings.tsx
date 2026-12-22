import { createFileRoute } from '@tanstack/react-router'
import { ConsensiAdminPage } from '@/features/admin/consensi'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/privacy-settings')({ component: ConsensiAdminPage })

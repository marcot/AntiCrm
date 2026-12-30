import { createFileRoute } from '@tanstack/react-router'
import { ConservazioneAdminPage } from '@/features/admin/conservazione'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/conservazione')({ component: ConservazioneAdminPage })

import { createFileRoute } from '@tanstack/react-router'
import { LeadAdminPage } from '@/features/admin/lead'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/lead')({ component: LeadAdminPage })

import { createFileRoute } from '@tanstack/react-router'
import { SettingsDiagnostica } from '@/features/settings/diagnostica'

export const Route = createFileRoute('/_authenticated/setup/_impostazioni/diagnostics')({
  component: SettingsDiagnostica,
})

import { createFileRoute } from '@tanstack/react-router'
import { McpKeysPage } from '@/features/admin/mcp-keys'

export const Route = createFileRoute('/_authenticated/setup/_amministrazione/mcp-keys')({
  component: McpKeysPage,
})

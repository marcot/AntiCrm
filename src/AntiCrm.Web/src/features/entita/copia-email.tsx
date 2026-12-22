import type { MouseEvent } from 'react'
import { useI18n } from '@/i18n/provider'
import { Copy } from 'lucide-react'
import { toast } from 'sonner'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'

/** Copia l'indirizzo mostrato, anche quando il campo contiene modifiche non ancora salvate. */
export function CopiaEmail({
  email,
  className,
}: {
  email: string | null | undefined
  className?: string
}) {
  const { t } = useI18n()
  if (!email?.trim()) return null

  const copia = async (event: MouseEvent<HTMLButtonElement>) => {
    event.stopPropagation()
    try {
      await navigator.clipboard.writeText(email.trim())
      toast.success(t('email.copied'))
    } catch {
      toast.error(t('email.copyFailed'))
    }
  }

  return (
    <Button
      type='button'
      variant='ghost'
      size='icon'
      className={cn(
        'size-7 shrink-0 text-muted-foreground hover:text-foreground',
        className
      )}
      onClick={copia}
      aria-label={t('email.copy')}
      title={t('email.copy')}
    >
      <Copy className='size-4' aria-hidden />
    </Button>
  )
}

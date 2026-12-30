import { useI18n } from '@/i18n/provider'
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from '@/components/ui/popover'
import {
  Tooltip,
  TooltipContent,
  TooltipTrigger,
} from '@/components/ui/tooltip'
import { TestoConLink } from '@/components/testo-con-link'

/** Anteprima compatta; la nota completa si legge anche al tocco e con la tastiera. */
export function NotaProposta({ testo }: { testo: string }) {
  const { t } = useI18n()

  return (
    <Popover>
      <Tooltip>
        <TooltipTrigger asChild>
          <PopoverTrigger asChild>
            <button
              type='button'
              className='mt-1 block w-full cursor-help rounded-sm text-start text-xs leading-relaxed text-muted-foreground underline-offset-2 hover:text-foreground hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring'
            >
              <span className='sr-only'>{t('suggestions.fullNote')}: </span>
              <span className='line-clamp-2 [overflow-wrap:anywhere] whitespace-pre-wrap'>
                {testo}
              </span>
            </button>
          </PopoverTrigger>
        </TooltipTrigger>
        <TooltipContent
          side='bottom'
          align='start'
          sideOffset={6}
          collisionPadding={16}
          className='max-h-(--radix-tooltip-content-available-height) max-w-[min(36rem,calc(100vw-2rem))] overflow-y-auto text-sm leading-relaxed text-wrap [overflow-wrap:anywhere] whitespace-pre-wrap'
        >
          {testo}
        </TooltipContent>
      </Tooltip>
      <PopoverContent
        side='bottom'
        align='start'
        sideOffset={6}
        collisionPadding={16}
        aria-label={t('suggestions.fullNote')}
        tabIndex={0}
        className='max-h-(--radix-popover-content-available-height) w-[min(36rem,calc(100vw-2rem))] overflow-y-auto text-sm leading-relaxed [overflow-wrap:anywhere] whitespace-pre-wrap'
      >
        <TestoConLink testo={testo} />
      </PopoverContent>
    </Popover>
  )
}

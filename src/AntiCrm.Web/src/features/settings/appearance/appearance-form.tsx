import { z } from 'zod'
import { useForm } from 'react-hook-form'
import { ChevronDownIcon } from '@radix-ui/react-icons'
import { zodResolver } from '@hookform/resolvers/zod'
import { fonts, fontLabels } from '@/config/fonts'
import { useI18n } from '@/i18n/provider'
import { toast } from 'sonner'
import { cn } from '@/lib/utils'
import {
  accessibilityContrasts,
  accessibilityFocus,
  accessibilityFontSizes,
  accessibilityMotion,
  useAccessibility,
} from '@/context/accessibility-provider'
import { useFont } from '@/context/font-provider'
import { useTheme } from '@/context/theme-provider'
import { Button, buttonVariants } from '@/components/ui/button'
import {
  Form,
  FormControl,
  FormDescription,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'
import { RadioGroup, RadioGroupItem } from '@/components/ui/radio-group'
import { Switch } from '@/components/ui/switch'

const appearanceFormSchema = z.object({
  // «system» è il tema predefinito finché l'utente non ne sceglie uno: senza, il form non si salverebbe.
  theme: z.enum(['light', 'dark', 'system']),
  font: z.enum(fonts),
  fontSize: z.enum(accessibilityFontSizes),
  contrast: z.enum(accessibilityContrasts),
  motion: z.enum(accessibilityMotion),
  focus: z.enum(accessibilityFocus),
})

type AppearanceFormValues = z.infer<typeof appearanceFormSchema>

export function AppearanceForm() {
  const { font, setFont } = useFont()
  const { theme, setTheme } = useTheme()
  const {
    fontSize,
    contrast,
    motion,
    focus,
    setFontSize,
    setContrast,
    setMotion,
    setFocus,
  } = useAccessibility()
  const { t, preference, availableLocales, setPreference } = useI18n()

  const defaultValues: Partial<AppearanceFormValues> = {
    theme: theme as AppearanceFormValues['theme'],
    font,
    fontSize,
    contrast,
    motion,
    focus,
  }

  const form = useForm<AppearanceFormValues>({
    resolver: zodResolver(appearanceFormSchema),
    defaultValues,
  })

  function onSubmit(data: AppearanceFormValues) {
    if (data.font != font) setFont(data.font)
    if (data.theme != theme) setTheme(data.theme)
    if (data.fontSize != fontSize) setFontSize(data.fontSize)
    if (data.contrast != contrast) setContrast(data.contrast)
    if (data.motion != motion) setMotion(data.motion)
    if (data.focus != focus) setFocus(data.focus)

    toast.success(t('common.preferencesSaved'))
  }

  return (
    <Form {...form}>
      <form onSubmit={form.handleSubmit(onSubmit)} className='space-y-8'>
        <div className='grid gap-2'>
          <label htmlFor='appearance-language' className='text-sm font-medium'>
            {t('common.language')}
          </label>
          <select
            id='appearance-language'
            className={cn(
              buttonVariants({ variant: 'outline' }),
              'w-50 appearance-none font-normal dark:bg-background dark:hover:bg-background'
            )}
            value={preference}
            onChange={(event) => void setPreference(event.target.value)}
          >
            <option value='auto'>{t('common.languageAuto')}</option>
            {availableLocales.map((locale) => (
              <option key={locale} value={locale}>
                {locale === 'it'
                  ? t('common.italian')
                  : locale === 'en'
                    ? t('common.english')
                    : locale}
              </option>
            ))}
          </select>
          <p className='font-manrope text-sm text-muted-foreground'>
            {t('settings.languageDescription')}
          </p>
        </div>
        <FormField
          control={form.control}
          name='font'
          render={({ field }) => (
            <FormItem>
              <FormLabel>{t('appearance.font')}</FormLabel>
              <div className='relative w-max'>
                <FormControl>
                  <select
                    className={cn(
                      buttonVariants({ variant: 'outline' }),
                      'w-50 appearance-none font-normal',
                      'dark:bg-background dark:hover:bg-background'
                    )}
                    {...field}
                  >
                    {fonts.map((font) => (
                      <option key={font} value={font}>
                        {fontLabels[font]}
                      </option>
                    ))}
                  </select>
                </FormControl>
                <ChevronDownIcon className='absolute inset-e-3 top-2.5 h-4 w-4 opacity-50' />
              </div>
              <FormDescription className='font-manrope'>
                {t('appearance.fontDescription')}
              </FormDescription>
              <FormMessage />
            </FormItem>
          )}
        />
        <FormField
          control={form.control}
          name='theme'
          render={({ field }) => (
            <FormItem>
              <FormLabel>{t('appearance.theme')}</FormLabel>
              <FormDescription>
                {t('appearance.themeDescription')}
              </FormDescription>
              <FormMessage />
              <RadioGroup
                onValueChange={field.onChange}
                defaultValue={field.value}
                className='grid max-w-md grid-cols-2 gap-8 pt-2'
              >
                <FormItem>
                  <FormLabel className='[&:has([data-state=checked])>div]:border-primary'>
                    <FormControl>
                      <RadioGroupItem value='light' className='sr-only' />
                    </FormControl>
                    <div className='items-center rounded-md border-2 border-muted p-1 hover:border-accent'>
                      <div className='space-y-2 rounded-sm bg-[#ecedef] p-2'>
                        <div className='space-y-2 rounded-md bg-white p-2 shadow-xs'>
                          <div className='h-2 w-20 rounded-lg bg-[#ecedef]' />
                          <div className='h-2 w-25 rounded-lg bg-[#ecedef]' />
                        </div>
                        <div className='flex items-center space-x-2 rounded-md bg-white p-2 shadow-xs'>
                          <div className='h-4 w-4 rounded-full bg-[#ecedef]' />
                          <div className='h-2 w-25 rounded-lg bg-[#ecedef]' />
                        </div>
                        <div className='flex items-center space-x-2 rounded-md bg-white p-2 shadow-xs'>
                          <div className='h-4 w-4 rounded-full bg-[#ecedef]' />
                          <div className='h-2 w-25 rounded-lg bg-[#ecedef]' />
                        </div>
                      </div>
                    </div>
                    <span className='block w-full p-2 text-center font-normal'>
                      {t('appearance.light')}
                    </span>
                  </FormLabel>
                </FormItem>
                <FormItem>
                  <FormLabel className='[&:has([data-state=checked])>div]:border-primary'>
                    <FormControl>
                      <RadioGroupItem value='dark' className='sr-only' />
                    </FormControl>
                    <div className='items-center rounded-md border-2 border-muted bg-popover p-1 hover:bg-accent hover:text-accent-foreground'>
                      <div className='space-y-2 rounded-sm bg-slate-950 p-2'>
                        <div className='space-y-2 rounded-md bg-slate-800 p-2 shadow-xs'>
                          <div className='h-2 w-20 rounded-lg bg-slate-400' />
                          <div className='h-2 w-25 rounded-lg bg-slate-400' />
                        </div>
                        <div className='flex items-center space-x-2 rounded-md bg-slate-800 p-2 shadow-xs'>
                          <div className='h-4 w-4 rounded-full bg-slate-400' />
                          <div className='h-2 w-25 rounded-lg bg-slate-400' />
                        </div>
                        <div className='flex items-center space-x-2 rounded-md bg-slate-800 p-2 shadow-xs'>
                          <div className='h-4 w-4 rounded-full bg-slate-400' />
                          <div className='h-2 w-25 rounded-lg bg-slate-400' />
                        </div>
                      </div>
                    </div>
                    <span className='block w-full p-2 text-center font-normal'>
                      {t('appearance.dark')}
                    </span>
                  </FormLabel>
                </FormItem>
              </RadioGroup>
            </FormItem>
          )}
        />

        <div className='space-y-6 border-t pt-8'>
          <div className='space-y-1'>
            <h3 className='text-base font-semibold'>
              {t('appearance.accessibility')}
            </h3>
            <p className='text-sm text-muted-foreground'>
              {t('appearance.accessibilityDescription')}
            </p>
          </div>

          <FormField
            control={form.control}
            name='fontSize'
            render={({ field }) => (
              <FormItem>
                <FormLabel>{t('appearance.fontSize')}</FormLabel>
                <FormDescription>
                  {t('appearance.fontSizeDescription')}
                </FormDescription>
                <FormControl>
                  <RadioGroup
                    value={field.value}
                    onValueChange={field.onChange}
                    aria-label={t('appearance.fontSize')}
                    className='grid max-w-2xl gap-2 pt-2 sm:grid-cols-3'
                  >
                    {(
                      [
                        ['default', t('appearance.fontSizeDefault'), 'Aa'],
                        ['large', t('appearance.fontSizeLarge'), 'Aa'],
                        ['larger', t('appearance.fontSizeLarger'), 'Aa'],
                      ] as const
                    ).map(([value, label, preview]) => (
                      <FormItem key={value}>
                        <FormLabel className='[&:has([data-state=checked])>div]:border-primary'>
                          <FormControl>
                            <RadioGroupItem value={value} className='sr-only' />
                          </FormControl>
                          <div className='flex min-h-20 cursor-pointer flex-col justify-between rounded-md border-2 border-muted p-3 hover:border-accent'>
                            <span
                              className={cn(
                                'leading-none font-semibold',
                                value === 'default' && 'text-lg',
                                value === 'large' && 'text-xl',
                                value === 'larger' && 'text-2xl'
                              )}
                            >
                              {preview}
                            </span>
                            <span className='text-sm font-normal'>{label}</span>
                          </div>
                        </FormLabel>
                      </FormItem>
                    ))}
                  </RadioGroup>
                </FormControl>
                <FormMessage />
              </FormItem>
            )}
          />

          <FormField
            control={form.control}
            name='contrast'
            render={({ field }) => (
              <FormItem>
                <FormLabel>{t('appearance.contrast')}</FormLabel>
                <FormDescription>
                  {t('appearance.contrastDescription')}
                </FormDescription>
                <FormControl>
                  <RadioGroup
                    value={field.value}
                    onValueChange={field.onChange}
                    aria-label={t('appearance.contrast')}
                    className='grid max-w-2xl gap-2 pt-2 sm:grid-cols-2'
                  >
                    {(
                      [
                        ['default', t('appearance.contrastDefault')],
                        ['high', t('appearance.contrastHigh')],
                      ] as const
                    ).map(([value, label]) => (
                      <FormItem key={value}>
                        <FormLabel className='[&:has([data-state=checked])>div]:border-primary'>
                          <FormControl>
                            <RadioGroupItem value={value} className='sr-only' />
                          </FormControl>
                          <div className='flex min-h-14 cursor-pointer items-center rounded-md border-2 border-muted px-3 py-2 hover:border-accent'>
                            <span className='text-sm font-normal'>{label}</span>
                          </div>
                        </FormLabel>
                      </FormItem>
                    ))}
                  </RadioGroup>
                </FormControl>
                <FormMessage />
              </FormItem>
            )}
          />

          <FormField
            control={form.control}
            name='motion'
            render={({ field }) => (
              <FormItem>
                <FormLabel>{t('appearance.motion')}</FormLabel>
                <FormDescription>
                  {t('appearance.motionDescription')}
                </FormDescription>
                <FormControl>
                  <RadioGroup
                    value={field.value}
                    onValueChange={field.onChange}
                    aria-label={t('appearance.motion')}
                    className='grid max-w-2xl gap-2 pt-2 sm:grid-cols-3'
                  >
                    {(
                      [
                        ['system', t('appearance.motionSystem')],
                        ['reduce', t('appearance.motionReduce')],
                        ['normal', t('appearance.motionNormal')],
                      ] as const
                    ).map(([value, label]) => (
                      <FormItem key={value}>
                        <FormLabel className='[&:has([data-state=checked])>div]:border-primary'>
                          <FormControl>
                            <RadioGroupItem value={value} className='sr-only' />
                          </FormControl>
                          <div className='flex min-h-14 cursor-pointer items-center rounded-md border-2 border-muted px-3 py-2 hover:border-accent'>
                            <span className='text-sm font-normal'>{label}</span>
                          </div>
                        </FormLabel>
                      </FormItem>
                    ))}
                  </RadioGroup>
                </FormControl>
                <FormMessage />
              </FormItem>
            )}
          />

          <FormField
            control={form.control}
            name='focus'
            render={({ field }) => (
              <FormItem className='flex max-w-2xl flex-row items-center justify-between gap-4 rounded-md border p-4'>
                <div className='space-y-1'>
                  <FormLabel htmlFor='appearance-strong-focus'>
                    {t('appearance.strongFocus')}
                  </FormLabel>
                  <FormDescription>
                    {t('appearance.strongFocusDescription')}
                  </FormDescription>
                </div>
                <FormControl>
                  <Switch
                    id='appearance-strong-focus'
                    checked={field.value === 'strong'}
                    onCheckedChange={(checked) =>
                      field.onChange(checked ? 'strong' : 'default')
                    }
                    aria-label={t('appearance.strongFocus')}
                  />
                </FormControl>
              </FormItem>
            )}
          />
        </div>

        <Button type='submit'>{t('common.save')}</Button>
      </form>
    </Form>
  )
}

import { useEffect, useMemo, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import { Check, ChevronsUpDown, Loader2 } from 'lucide-react'
import { toast } from 'sonner'
import {
  api,
  errorMessage,
  fieldErrors,
  type ContattoDettaglio,
  type QueryResult,
} from '@/lib/api'
import { Button } from '@/components/ui/button'
import {
  Command,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from '@/components/ui/command'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Label } from '@/components/ui/label'
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from '@/components/ui/popover'
import { CampiForm } from '@/features/entita/campi-form'
import { disponiSezioni, useLayoutUtente } from '@/features/entita/layout'
import {
  useSezioniContatto,
  useValoriPredefiniti,
} from '@/features/entita/definizioni'

type AziendaOpzione = {
  id: number
  ragioneSociale: string
  citta: string | null
}

/** Dialog condiviso per creare Contatti dalla lista generale o dalla scheda Azienda. */
export function NuovoContattoDialog({
  aziendaId,
  open,
  onOpenChange,
  onCreated,
}: {
  /** Quando valorizzato, l'Azienda è già nota e il selettore non viene mostrato. */
  aziendaId?: number
  open: boolean
  onOpenChange: (open: boolean) => void
  onCreated?: (contatto: ContattoDettaglio) => void
}) {
  const { t } = useI18n()
  const sezioni = useSezioniContatto()
  // Stesso ordine della scheda: il layout dell'Admin, senza i campi nascosti per il ruolo.
  const { data: layoutContatto } = useLayoutUtente('contatto')
  const sezioniDisposte = useMemo(
    () => sezioni && disponiSezioni(sezioni, layoutContatto, t('objectManager.layoutAltriCampi')),
    [sezioni, layoutContatto, t]
  )
  const defaults = useValoriPredefiniti('Contatto')
  const qc = useQueryClient()
  const [aziendaScelta, setAziendaScelta] = useState<AziendaOpzione | null>(
    null
  )

  const chiudi = (next: boolean) => {
    if (!next) setAziendaScelta(null)
    onOpenChange(next)
  }

  return (
    <Dialog open={open} onOpenChange={chiudi}>
      <DialogContent className='max-h-[90svh] overflow-y-auto sm:max-w-2xl'>
        <DialogHeader>
          <DialogTitle>{t('contacts.new')}</DialogTitle>
          <DialogDescription>{t('contacts.newDescription')}</DialogDescription>
        </DialogHeader>
        {aziendaId === undefined && (
          <AziendaPicker value={aziendaScelta} onChange={setAziendaScelta} />
        )}
        {(aziendaId !== undefined || aziendaScelta) && sezioniDisposte && (
          <CampiForm
            idPrefix='nuovo-contatto'
            sezioni={sezioniDisposte}
            valori={defaults ?? {}}
            submitLabel={t('common.add')}
            allowNoChanges
            onCancel={() => chiudi(false)}
            onSubmit={async (cambiati) => {
              const idAzienda = aziendaId ?? aziendaScelta?.id
              if (idAzienda === undefined) return
              try {
                const { data } = await api.post<ContattoDettaglio>(
                  '/contatti',
                  {
                    aziendaId: idAzienda,
                    campi: { ...defaults, ...cambiati },
                  }
                )
                toast.success(t('contacts.added', { key: data.crmKey }))
                await qc.invalidateQueries({ queryKey: ['azienda', idAzienda] })
                await qc.invalidateQueries({ queryKey: ['lista'] })
                chiudi(false)
                onCreated?.(data)
              } catch (e) {
                // Un errore di validazione si mostra inline sotto il campo (col link al record in conflitto):
                // il toast resta solo come fallback per gli errori senza campo associato.
                if (Object.keys(fieldErrors(e)).length === 0)
                  toast.error(errorMessage(e))
                throw e
              }
            }}
          />
        )}
      </DialogContent>
    </Dialog>
  )
}

function AziendaPicker({
  value,
  onChange,
}: {
  value: AziendaOpzione | null
  onChange: (azienda: AziendaOpzione | null) => void
}) {
  const { t } = useI18n()
  const [open, setOpen] = useState(false)
  const [testo, setTesto] = useState('')
  const [query, setQuery] = useState('')

  useEffect(() => {
    const timer = setTimeout(() => setQuery(testo.trim()), 250)
    return () => clearTimeout(timer)
  }, [testo])

  const {
    data: righe = [],
    isFetching,
    error,
  } = useQuery({
    queryKey: ['contatti', 'lookup-aziende', query],
    enabled: open && query.length >= 2,
    staleTime: 15_000,
    queryFn: async () =>
      (
        await api.post<QueryResult>('/aziende/query', {
          q: query,
          pageSize: 20,
          columns: ['ragioneSociale', 'citta'],
        })
      ).data.rows.map((riga) => ({
        id: riga.id,
        ragioneSociale: String(riga.ragioneSociale ?? ''),
        citta: typeof riga.citta === 'string' ? riga.citta : null,
      })),
  })

  return (
    <div className='grid gap-1.5'>
      <Label htmlFor='nuovo-contatto-azienda'>{t('contacts.company')}</Label>
      <Popover open={open} onOpenChange={setOpen}>
        <PopoverTrigger asChild>
          <Button
            id='nuovo-contatto-azienda'
            type='button'
            variant='outline'
            role='combobox'
            aria-expanded={open}
            className='w-full justify-between font-normal'
          >
            <span className={value ? '' : 'text-muted-foreground'}>
              {value?.ragioneSociale ?? t('contacts.chooseCompany')}
            </span>
            <ChevronsUpDown className='size-4 shrink-0 opacity-50' />
          </Button>
        </PopoverTrigger>
        <PopoverContent
          align='start'
          className='w-[var(--radix-popover-trigger-width)] p-0'
        >
          <Command shouldFilter={false}>
            <CommandInput
              value={testo}
              onValueChange={setTesto}
              placeholder={t('contacts.searchCompany')}
              aria-label={t('contacts.searchCompany')}
            />
            <CommandList aria-busy={isFetching}>
              {query.length < 2 ? (
                <p className='px-3 py-6 text-center text-sm text-muted-foreground'>
                  {t('contacts.searchCompanyHint')}
                </p>
              ) : isFetching && righe.length === 0 ? (
                <p className='flex items-center justify-center gap-2 px-3 py-6 text-sm text-muted-foreground'>
                  <Loader2 className='size-4 animate-spin' aria-hidden='true' />
                  {t('relation.loading')}
                </p>
              ) : (
                <CommandEmpty>{t('relation.notFound')}</CommandEmpty>
              )}
              {error && (
                <p role='alert' className='px-3 py-2 text-sm text-destructive'>
                  {t('relation.unavailable', { error: errorMessage(error) })}
                </p>
              )}
              {righe.length > 0 && (
                <CommandGroup>
                  {righe.map((azienda) => (
                    <CommandItem
                      key={azienda.id}
                      value={`${azienda.id}-${azienda.ragioneSociale}`}
                      onSelect={() => {
                        onChange(azienda)
                        setOpen(false)
                      }}
                    >
                      <Check
                        className={`size-4 ${azienda.id === value?.id ? 'opacity-100' : 'opacity-0'}`}
                        aria-hidden='true'
                      />
                      <span className='truncate'>{azienda.ragioneSociale}</span>
                      {azienda.citta && (
                        <span className='ms-auto truncate text-xs text-muted-foreground'>
                          {String(azienda.citta)}
                        </span>
                      )}
                    </CommandItem>
                  ))}
                </CommandGroup>
              )}
            </CommandList>
          </Command>
        </PopoverContent>
      </Popover>
      {!value && (
        <p className='text-xs text-muted-foreground'>
          {t('contacts.chooseCompanyDescription')}
        </p>
      )}
    </div>
  )
}

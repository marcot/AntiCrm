import { useEffect, useMemo, useRef, useState } from 'react'
import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  ChevronLeft,
  ChevronRight,
  Check,
  ChevronDown,
  Loader2,
  SearchIcon,
  Trash2,
  X,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe, useUtenti } from '@/stores/auth-store'
import {
  api,
  errorMessage,
  type Colonna,
  type Entita,
  type QueryResult,
  type Riga,
} from '@/lib/api'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import {
  Command,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from '@/components/ui/command'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from '@/components/ui/popover'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { Cella } from '@/features/entita/cella'
import { ColonnePicker } from '@/features/entita/colonne'
import { CopiaEmail } from '@/features/entita/copia-email'
import {
  type DefRelazione,
  type LinkRecord,
  type RelazioneInEntrataGruppo,
  percorsoRecord,
  useOggetti,
  useSchemaRelazioni,
} from './api'

type LookupRecord = {
  id: number
  titolo: string
  sottotitolo?: string | null
}

/** Colonne scelte dall'utente per una tabella correlata: nel browser, per utente e per tipo di record elencato. */
function useColonneScelte(chiave: string) {
  const [scelte, setScelte] = useState<string[] | null>(() => {
    try {
      const v = JSON.parse(localStorage.getItem(chiave) ?? 'null')
      return Array.isArray(v) && v.length > 0 ? (v as string[]) : null
    } catch {
      return null
    }
  })
  const imposta = (cols: string[]) => {
    // Nessuna colonna non ha senso: si torna alle predefinite.
    const nuove = cols.length > 0 ? cols : null
    setScelte(nuove)
    try {
      if (nuove) localStorage.setItem(chiave, JSON.stringify(nuove))
      else localStorage.removeItem(chiave)
    } catch {
      // Il browser può rifiutare la scrittura: la scelta vale comunque finché la pagina resta aperta.
    }
  }
  return [scelte, imposta] as const
}

function useDebounced(value: string, ms: number) {
  const [debounced, setDebounced] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), ms)
    return () => clearTimeout(timer)
  }, [value, ms])
  return debounced
}

/** Griglia inversa usata nei tab dei record sul lato 1 della relazione N:1. */
export function RelazioniGriglia({
  targetTipo,
  targetOggettoId,
  targetId,
  group,
}: {
  targetTipo: string
  targetOggettoId: number | null
  targetId: number
  group: RelazioneInEntrataGruppo
}) {
  const { t } = useI18n()
  const { nome: nomeUtente } = useUtenti()
  const me = useMe()
  const qc = useQueryClient()
  const [scelte, impostaScelte] = useColonneScelte(
    `anticrm.colonne-correlate.${me?.id ?? ''}.${group.sorgenteTipo}.${group.sorgenteOggettoId ?? 0}`
  )
  // Le attività si cancellano dalla riga, senza conferma.
  const eliminabile =
    group.sorgenteTipo === 'oggetto' &&
    group.sorgenteOggettoId !== null &&
    group.sorgenteNome === 'attivita'
  const elimina = useMutation({
    mutationFn: async (rigaId: number) =>
      api.delete(`/oggetti/${group.sorgenteOggettoId}/records/${rigaId}`),
    onSuccess: () => {
      toast.success(t('objects.deleted'))
      qc.invalidateQueries({ queryKey: ['relazione-incoming-query'] })
      qc.invalidateQueries({ queryKey: ['oggetto-query'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const sourceEntita: Entita =
    group.sorgenteTipo === 'azienda' ? 'Azienda' : 'Contatto'
  const catalogUrl =
    group.sorgenteTipo === 'oggetto'
      ? `/oggetti/${group.sorgenteOggettoId}/catalogo`
      : `/catalogo/${sourceEntita}`
  const {
    data: catalogo = [],
    error: catalogoError,
    isLoading: catalogoLoading,
  } = useQuery<Colonna[]>({
    queryKey: [
      'relazione-catalogo',
      group.sorgenteTipo,
      group.sorgenteOggettoId,
      catalogUrl,
    ],
    enabled:
      group.sorgenteTipo !== 'oggetto' || group.sorgenteOggettoId !== null,
    queryFn: async () => (await api.get<Colonna[]>(catalogUrl)).data,
    staleTime: 60_000,
  })
  const colonne = useMemo(() => {
    const principale =
      group.sorgenteTipo === 'azienda'
        ? 'ragioneSociale'
        : group.sorgenteTipo === 'contatto'
          ? 'nomeCompleto'
          : 'titolo'
    // Colonne scelte dall'utente (quelle che il catalogo non conosce più si ignorano).
    if (scelte) {
      const scelta = scelte
        .map((k) => catalogo.find((x) => x.key === k))
        .filter((x): x is Colonna => !!x)
      if (scelta.length > 0) return scelta
    }
    const prima = catalogo.find((x) => x.key === principale)
    const visibili = catalogo.filter((x) => x.defaultVisibile)
    return [prima, ...visibili]
      .filter((x): x is Colonna => !!x)
      .filter((x, i, all) => all.findIndex((y) => y.key === x.key) === i)
      .slice(0, 7)
  }, [catalogo, group.sorgenteTipo, scelte])
  const [testo, setTesto] = useState('')
  const ricerca = useDebounced(testo.trim(), 250)
  const [page, setPage] = useState(1)
  const query = useMemo(
    () => ({
      q: ricerca || undefined,
      filters: [],
      sort: colonne[0] ? [{ field: colonne[0].key, desc: false }] : [],
      columns: colonne.map((x) => x.key),
      page,
      // L'API forza comunque questo valore: tenerlo qui rende esplicito il contratto della scheda.
      pageSize: 10,
    }),
    [colonne, page, ricerca]
  )
  const {
    data: result,
    error: queryError,
    isFetching,
    isLoading,
  } = useQuery<QueryResult>({
    queryKey: [
      'relazione-incoming-query',
      targetTipo,
      targetOggettoId,
      targetId,
      group.key,
      group.sorgenteTipo,
      group.sorgenteOggettoId,
      query,
    ],
    enabled: !catalogoError && colonne.length > 0,
    placeholderData: keepPreviousData,
    queryFn: async () =>
      (
        await api.post<QueryResult>(
          `/relazioni/${targetTipo}/${targetId}/incoming/query`,
          {
            sorgenteTipo: group.sorgenteTipo,
            sorgenteOggettoId: group.sorgenteOggettoId,
            query,
          },
          {
            params:
              targetTipo === 'oggetto'
                ? { oggettoId: targetOggettoId ?? undefined }
                : undefined,
          }
        )
      ).data,
  })
  const errore = catalogoError ?? queryError
  const rows = result?.rows ?? []
  const total = result?.total ?? 0
  const pagine = Math.max(1, Math.ceil(total / 10))
  const path = (id: number) =>
    percorsoRecord(
      group.sorgenteTipo,
      group.sorgenteOggettoId,
      id,
      group.sorgenteNome
    )

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>{group.label}</h2>
        </CardTitle>
      </CardHeader>
      <CardContent className='grid gap-3'>
        <div className='flex flex-wrap items-center justify-between gap-2'>
          <div className='relative w-full sm:max-w-sm'>
            <SearchIcon
              className='pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground'
              aria-hidden='true'
            />
            <Input
              type='search'
              value={testo}
              onChange={(e) => {
                setTesto(e.target.value)
                setPage(1)
              }}
              placeholder={t('relation.searchRecord')}
              aria-label={t('relation.search', { label: group.label })}
              className='ps-8'
            />
          </div>
          <ColonnePicker
            colonne={catalogo}
            visibili={colonne.map((x) => x.key)}
            onChange={impostaScelte}
          />
        </div>
        {errore && (
          <p role='alert' className='text-sm text-destructive'>
            {t('relation.unavailable', { error: errorMessage(errore) })}
          </p>
        )}
        <div
          className={cn(
            'overflow-x-auto rounded-md border',
            isFetching && 'opacity-70 transition-opacity'
          )}
        >
          <Table>
            <TableHeader>
              <TableRow>
                {colonne.map((col) => (
                  <TableHead scope='col' key={col.key}>
                    {col.label}
                  </TableHead>
                ))}
                {eliminabile && (
                  <TableHead scope='col' className='w-px'>
                    <span className='sr-only'>{t('common.delete')}</span>
                  </TableHead>
                )}
              </TableRow>
            </TableHeader>
            <TableBody>
              {catalogoLoading || isLoading
                ? Array.from({ length: 3 }).map((_, i) => (
                    <TableRow key={i}>
                      <TableCell
                        colSpan={
                          Math.max(1, colonne.length) + (eliminabile ? 1 : 0)
                        }
                      >
                        <span className='block h-5 animate-pulse rounded bg-muted' />
                      </TableCell>
                    </TableRow>
                  ))
                : rows.map((row: Riga) => (
                    <TableRow key={row.id}>
                      {colonne.map((col, i) => (
                        <TableCell key={col.key} className='py-2'>
                          {i === 0 ? (
                            path(row.id) ? (
                              <span className='inline-flex items-center gap-1'>
                                <Link
                                  to={path(row.id)!}
                                  className='font-medium text-primary underline-offset-2 hover:underline'
                                >
                                  <Cella
                                    col={col}
                                    value={row[col.key]}
                                    nomeUtente={nomeUtente}
                                    mostraCopia={false}
                                  />
                                </Link>
                                {col.tipo === 'Email' && (
                                  <CopiaEmail
                                    email={
                                      row[col.key] == null
                                        ? null
                                        : String(row[col.key])
                                    }
                                  />
                                )}
                              </span>
                            ) : (
                              <Cella
                                col={col}
                                value={row[col.key]}
                                nomeUtente={nomeUtente}
                              />
                            )
                          ) : (
                            <Cella
                              col={col}
                              value={row[col.key]}
                              nomeUtente={nomeUtente}
                            />
                          )}
                        </TableCell>
                      ))}
                      {eliminabile && (
                        <TableCell className='py-2 text-right'>
                          <Button
                            variant='ghost'
                            size='icon'
                            className='size-8 text-muted-foreground hover:text-destructive'
                            disabled={
                              elimina.isPending && elimina.variables === row.id
                            }
                            onClick={() => elimina.mutate(row.id)}
                            aria-label={t('common.delete')}
                            title={t('common.delete')}
                          >
                            <Trash2 />
                          </Button>
                        </TableCell>
                      )}
                    </TableRow>
                  ))}
              {!catalogoLoading && !isLoading && !rows.length && (
                <TableRow>
                  <TableCell
                    colSpan={
                      Math.max(1, colonne.length) + (eliminabile ? 1 : 0)
                    }
                    className='py-10 text-center text-muted-foreground'
                  >
                    {ricerca
                      ? t('list.modifyCriteria')
                      : t('relation.noneLinked')}
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </div>
        <div className='flex flex-col gap-3 text-sm sm:flex-row sm:items-center sm:justify-between'>
          <p className='text-muted-foreground'>
            {total === 0
              ? t('list.results', { count: '0' })
              : t('list.range', {
                  from: (page - 1) * 10 + 1,
                  to: Math.min(page * 10, total),
                  count: total,
                })}
          </p>
          <div className='flex items-center justify-end gap-2'>
            <Button
              variant='outline'
              size='icon'
              className='size-8'
              disabled={page <= 1}
              onClick={() => setPage((p) => p - 1)}
              aria-label={t('list.previousPage')}
            >
              <ChevronLeft />
            </Button>
            <span className='tabular-nums'>
              {page} / {pagine}
            </span>
            <Button
              variant='outline'
              size='icon'
              className='size-8'
              disabled={page >= pagine}
              onClick={() => setPage((p) => p + 1)}
              aria-label={t('list.nextPage')}
            >
              <ChevronRight />
            </Button>
          </div>
        </div>
      </CardContent>
    </Card>
  )
}

/**
 * Salesforce-style record picker: one visible control, keyboard navigation, server search as the user types,
 * and a clear action. The old input-plus-select pair made the search and the choice feel like two unrelated steps.
 */
export function RelazioneInput({
  def,
  value,
  onChange,
  titolo,
  disabled = false,
}: {
  def: DefRelazione
  value: number | null
  onChange: (next: number | null) => void
  titolo?: string
  disabled?: boolean
}) {
  const { t } = useI18n()
  const [open, setOpen] = useState(false)
  const [q, setQ] = useState('')
  const query = useDebounced(q.trim(), 200)
  const {
    data: options = [],
    error: lookupError,
    isFetching,
  } = useQuery({
    queryKey: [
      'relazioni',
      'lookup',
      def.id,
      def.destinazioneTipo,
      def.destinazioneOggettoId,
      query,
    ],
    enabled: open,
    staleTime: 15_000,
    queryFn: async () =>
      (
        await api.get<LookupRecord[]>(
          `/relazioni/lookup/${def.destinazioneTipo}`,
          {
            params: {
              oggettoId: def.destinazioneOggettoId ?? undefined,
              q: query || undefined,
            },
          }
        )
      ).data,
  })
  const choices =
    value !== null && !options.some((o) => o.id === value)
      ? [{ id: value, titolo: titolo ?? `Record #${value}` }, ...options]
      : options
  const selected = choices.find((o) => o.id === value)
  const selectedTitle = selected?.titolo ?? t('relation.selectRecord')

  const scegli = (next: number | null) => {
    onChange(next)
    setQ('')
    setOpen(false)
  }

  return (
    <div className='grid gap-1.5'>
      <Label htmlFor={`rel-${def.id}`}>
        {def.etichetta}
        {def.obbligatoria && <span aria-hidden='true'> *</span>}
      </Label>
      <Popover
        open={open}
        onOpenChange={(next) => {
          setOpen(next)
          if (!next) setQ('')
        }}
      >
        <div className='relative'>
          <PopoverTrigger asChild>
            <Button
              id={`rel-${def.id}`}
              type='button'
              variant='outline'
              role='combobox'
              aria-expanded={open}
              disabled={disabled}
              className={cn(
                'w-full justify-between gap-2 pe-9 text-start font-normal',
                value === null && 'text-muted-foreground'
              )}
            >
              <span className='min-w-0 flex-1 truncate'>{selectedTitle}</span>
              <ChevronDown className='size-4 shrink-0 opacity-60' />
            </Button>
          </PopoverTrigger>
          {value !== null && !disabled && (
            <button
              type='button'
              aria-label={t('relation.clear')}
              className='absolute end-8 top-1/2 -translate-y-1/2 rounded-sm p-1 text-muted-foreground hover:bg-accent hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none'
              onPointerDown={(e) => e.stopPropagation()}
              onClick={() => scegli(null)}
            >
              <X className='size-4' />
            </button>
          )}
        </div>
        <PopoverContent
          align='start'
          className='w-[var(--radix-popover-trigger-width)] max-w-[calc(100vw-2rem)] min-w-72 p-0'
        >
          <Command shouldFilter={false}>
            <CommandInput
              value={q}
              onValueChange={setQ}
              placeholder={t('relation.searchRecord')}
              aria-label={t('relation.search', { label: def.etichetta })}
            />
            <CommandList aria-busy={isFetching}>
              {isFetching && options.length === 0 ? (
                <p className='flex items-center justify-center gap-2 px-3 py-6 text-sm text-muted-foreground'>
                  <Loader2 className='size-4 animate-spin' aria-hidden='true' />
                  {t('relation.loading')}
                </p>
              ) : !choices.length ? (
                <p className='px-3 py-6 text-center text-sm text-muted-foreground'>
                  {t('relation.notFound')}
                </p>
              ) : (
                <CommandGroup>
                  {!def.obbligatoria && value !== null && (
                    <CommandItem
                      value='clear-relation'
                      onSelect={() => scegli(null)}
                    >
                      <X />
                      {t('relation.none')}
                    </CommandItem>
                  )}
                  {choices.map((x) => (
                    <CommandItem
                      key={x.id}
                      value={`${x.id}-${x.titolo}`}
                      onSelect={() => scegli(x.id)}
                    >
                      <Check
                        className={cn(
                          'size-4',
                          x.id === value ? 'opacity-100' : 'opacity-0'
                        )}
                        aria-hidden='true'
                      />
                      <span className='grid min-w-0 gap-0.5'>
                        <span className='truncate'>{x.titolo}</span>
                        {x.sottotitolo && (
                          <span className='truncate text-xs text-muted-foreground'>
                            {x.sottotitolo}
                          </span>
                        )}
                      </span>
                    </CommandItem>
                  ))}
                </CommandGroup>
              )}
            </CommandList>
          </Command>
        </PopoverContent>
      </Popover>
      {lookupError && (
        <p role='alert' className='text-sm text-destructive'>
          {t('relation.searchUnavailable', {
            error: errorMessage(lookupError),
          })}
        </p>
      )}
    </div>
  )
}

export function RelazioniCard({
  tipo,
  oggettoId,
  id,
  version,
  mode = 'read',
  onVersionChange,
}: {
  tipo: string
  oggettoId: number | null
  id: number
  /** Versione del record: se indicata, un cambio concorrente dà 409 come per i campi. */
  version?: number
  /** In modifica si usa il picker; in lettura il valore è sempre un link al record. */
  mode?: 'read' | 'edit'
  onVersionChange?: (version: number) => void
}) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: oggetti = [] } = useOggetti()
  const { data: defs = [], error: schemaError } = useSchemaRelazioni(
    tipo,
    oggettoId
  )
  const outgoing = defs.filter(
    (d) => d.sorgenteTipo === tipo && d.sorgenteOggettoId === oggettoId
  )
  const {
    data: links = [],
    error: linksError,
    isFetching: linksLoading,
  } = useQuery({
    queryKey: ['links', tipo, id],
    enabled: outgoing.length > 0,
    queryFn: async () =>
      (await api.get<LinkRecord[]>(`/relazioni/${tipo}/${id}/links`)).data,
  })
  const [pending, setPending] = useState<number | null>(null)
  const versione = useRef(version)
  useEffect(() => {
    versione.current = version
  }, [version])
  const pathRecord = (
    recordTipo: string,
    recordOggettoId: number | null,
    recordId: number
  ) =>
    percorsoRecord(
      recordTipo,
      recordOggettoId,
      recordId,
      recordTipo === 'oggetto' && recordOggettoId !== null
        ? oggetti.find((o) => o.id === recordOggettoId)?.name
        : undefined
    )
  if (schemaError || linksError)
    return (
      <p role='alert' className='text-sm text-destructive'>
        {t('relation.unavailable', {
          error: errorMessage(schemaError ?? linksError),
        })}
      </p>
    )
  if (!outgoing.length) return null
  const change = async (d: DefRelazione, target: number | null) => {
    setPending(d.id)
    try {
      const response = await api.put<{ version?: number }>(
        `/relazioni/${d.id}/record/${id}`,
        { destinazioneId: target, version: versione.current }
      )
      if (response.data.version !== undefined) {
        versione.current = response.data.version
        onVersionChange?.(response.data.version)
      }
      await Promise.all([
        // Il collegamento incrementa la versione del record: la scheda va riletta prima di un altro salvataggio.
        qc.invalidateQueries({
          queryKey: [tipo === 'oggetto' ? 'record-oggetto' : tipo],
        }),
        qc.invalidateQueries({ queryKey: ['links'] }),
        qc.invalidateQueries({ queryKey: ['storico'] }),
        qc.invalidateQueries({ queryKey: ['calcolati-oggetto'] }),
        qc.invalidateQueries({ queryKey: ['oggetto-query'] }),
        qc.invalidateQueries({ queryKey: ['lista'] }),
      ])
      toast.success(t('relation.updated'))
    } catch (e) {
      toast.error(errorMessage(e))
    } finally {
      setPending(null)
    }
  }
  const contenuto = (
    <div
      className={cn(
        mode === 'read'
          ? 'grid gap-x-6 gap-y-4 sm:grid-cols-2 xl:grid-cols-3'
          : 'grid gap-5 sm:grid-cols-2'
      )}
    >
      {outgoing.map((d) => {
        const linked = links.find(
          (x) => x.direzione === 'uscita' && x.definizione.id === d.id
        )
        const path = linked
          ? pathRecord(
              d.destinazioneTipo,
              d.destinazioneOggettoId,
              linked.recordId
            )
          : null
        if (mode === 'read')
          return (
            <div key={d.id} className='min-w-0'>
              <span className='block text-xs leading-snug font-semibold text-muted-foreground'>
                {d.etichetta}
              </span>
              <span className='mt-0.5 block text-sm leading-normal break-words'>
                {linksLoading ? (
                  <span className='text-sm text-muted-foreground' role='status'>
                    {t('relation.loading')}
                  </span>
                ) : linked && path ? (
                  <Link
                    to={path}
                    className='text-primary underline-offset-2 hover:underline'
                  >
                    {linked.titolo}
                  </Link>
                ) : linked ? (
                  linked.titolo
                ) : (
                  <span className='text-muted-foreground'>—</span>
                )}
              </span>
            </div>
          )
        return (
          <fieldset
            key={d.id}
            disabled={pending === d.id || linksLoading}
            className='grid content-start gap-2'
          >
            <RelazioneInput
              def={d}
              value={linked?.recordId ?? null}
              titolo={linked?.titolo}
              disabled={pending === d.id || linksLoading}
              onChange={(n) => void change(d, n)}
            />
            {pending === d.id && (
              <p className='text-xs text-muted-foreground' role='status'>
                {t('relation.saving')}
              </p>
            )}
          </fieldset>
        )
      })}
    </div>
  )
  return (
    <section className='mt-5 grid gap-3 border-t border-border pt-5'>
      <h3 className='text-sm font-semibold'>{t('relation.cardTitle')}</h3>
      {contenuto}
    </section>
  )
}

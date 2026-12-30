import { Fragment, useEffect, useRef, useState } from 'react'
import { useQueries, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  ArrowDown,
  ArrowLeft,
  ArrowUp,
  ChartColumnIncreasing,
  Eye,
  Filter,
  Plus,
  Save,
  Settings2,
  Sigma,
  Trash2,
  X,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe } from '@/stores/auth-store'
import { api, errorMessage } from '@/lib/api'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { Switch } from '@/components/ui/switch'
import { Main } from '@/components/layout/main'
import { PulsanteEsporta } from '@/components/portabilita-pulsanti'
import { PageHeader } from '@/components/layout/page-header'
import type { Colonna } from '@/features/oggetti/api'
import { ValoreDataRelativa } from '@/features/entita/filtri'
import {
  haMisura,
  reportKey,
  usaFiltriInOr,
  useReportCatalog,
  useSavedReport,
  type Field,
  type Filter as ReportFilter,
  type Join,
  type Misura,
  type CondizioneMisura,
  type Nodo,
  type Ordine,
  type SavedReport,
  type Spec,
} from './api'
import { nodeOption, nodiDefinizione } from './nodi'

type AvailableField = {
  istanza: string
  campo: string
  label: string
  tipo: string
  opzioni?: string[] | null
  operatori?: string[]
}

const chiaveCampo = (field: Field) => `${field.istanza}\u0000${field.campo}`

function normalizzaOrdine(corrente: Field[], disponibili: Field[]) {
  const chiaviDisponibili = new Set(disponibili.map(chiaveCampo))
  const presenti = new Set<string>()
  const ordine = corrente.filter((field) => {
    const key = chiaveCampo(field)
    if (!chiaviDisponibili.has(key) || presenti.has(key)) return false
    presenti.add(key)
    return true
  })
  return [...ordine, ...disponibili.filter((field) => !presenti.has(chiaveCampo(field)))]
}

const local = (c: Colonna, n: Nodo) =>
  n.tipo === 'azienda'
    ? [
        'Azienda',
        'Contatti',
        'Campi custom',
        'Chiavi esterne',
        'Audit',
        'Privacy',
        'Campi calcolati',
      ].includes(c.gruppo)
    : n.tipo === 'contatto'
      ? [
          'Contatto',
          'Campi custom',
          'Verifiche',
          'Audit',
          'Privacy',
          'Campi calcolati',
        ].includes(c.gruppo) && !c.key.startsWith('azienda.')
      : ['Record', 'Campi custom', 'Audit', 'Campi calcolati'].includes(
          c.gruppo
        )

export function ReportDesignPage({ reportId }: { reportId?: string }) {
  const navigate = useNavigate()
  const { t } = useI18n()
  const qc = useQueryClient()
  const me = useMe()
  const numericId = reportId && reportId !== 'nuovo' ? Number(reportId) : null
  const invalidId =
    numericId !== null && (!Number.isInteger(numericId) || numericId <= 0)
  const isNew = reportId === undefined || reportId === 'nuovo'
  const detailQuery = useSavedReport(invalidId ? null : numericId)
  const hydratedId = useRef<number | null>(null)

  const [root, setRoot] = useState<Nodo>({ tipo: 'azienda', oggettoId: null })
  const [joins, setJoins] = useState<Join[]>([])
  const [columns, setColumns] = useState<Field[]>([
    { istanza: 'radice', campo: 'ragioneSociale' },
  ])
  const [columnSearch, setColumnSearch] = useState('')
  const [filters, setFilters] = useState<ReportFilter[]>([])
  const [sort, setSort] = useState<Ordine[]>([])
  const [groups, setGroups] = useState<Field[]>([])
  const [resultOrder, setResultOrder] = useState<Field[]>([])
  const [groupSearch, setGroupSearch] = useState('')
  const [measures, setMeasures] = useState<Misura[]>([])
  const [conditions, setConditions] = useState<CondizioneMisura[]>([])
  const [name, setName] = useState('')
  const [shared, setShared] = useState(false)
  const [savedId, setSavedId] = useState<number | null>(null)
  const [loadedOwnerId, setLoadedOwnerId] = useState<string | null>(null)
  const [dirty, setDirty] = useState(false)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const catalogQuery = useReportCatalog()
  const catalog = catalogQuery.data
  const objects = catalog?.oggetti ?? []
  const relations = catalog?.relazioni ?? []

  useEffect(() => {
    const report = detailQuery.data
    if (!report || numericId === null || hydratedId.current === numericId)
      return

    setRoot(report.definizione.radice)
    setJoins(report.definizione.join)
    setColumns(report.definizione.colonne)
    setGroups(report.definizione.raggruppamento ?? [])
    setResultOrder(report.definizione.ordineRisultato ?? [])
    setMeasures(report.definizione.misure ?? [])
    setConditions(report.definizione.condizioni ?? [])
    setColumnSearch('')
    setGroupSearch('')
    setFilters(
      report.definizione.filtri.map((f) => ({
        ...f,
        valore: String(f.valore ?? ''),
      }))
    )
    setSort(report.definizione.ordinamento)
    setSavedId(report.id)
    setLoadedOwnerId(report.ownerId)
    setName(report.nome)
    setShared(report.condiviso)
    setDirty(false)
    setError('')
    hydratedId.current = numericId
  }, [detailQuery.data, numericId])

  const nodes = nodiDefinizione(root, joins, relations)

  const fieldsQueries = useQueries({
    queries: nodes.map((n) => ({
      queryKey: ['report-fields', reportKey(n.node)],
      queryFn: async () =>
        (
          await api.get<Colonna[]>(
            n.node.tipo === 'oggetto'
              ? `/oggetti/${n.node.oggettoId}/catalogo`
              : `/catalogo/${n.node.tipo === 'azienda' ? 'Azienda' : 'Contatto'}`
          )
        ).data,
    })),
  })

  const available: AvailableField[] = nodes.flatMap((n, i) =>
    ((fieldsQueries[i]?.data as Colonna[] | undefined) ?? [])
      .filter((c) => local(c, n.node))
      .map((c) => ({
        istanza: n.id,
        campo: c.key,
        label: `${nodeOption(n.node, objects, t)} · ${c.label}`,
        tipo: c.tipo,
        opzioni: c.opzioni,
        operatori: c.operatori,
      }))
  )
  const ricercaColonne = columnSearch.trim().toLocaleLowerCase()
  const availableColumns = ricercaColonne
    ? available.filter((field) =>
        `${field.label} ${field.campo}`
          .toLocaleLowerCase()
          .includes(ricercaColonne)
      )
    : available
  const ricercaRaggruppamenti = groupSearch.trim().toLocaleLowerCase()
  const availableGroups = ricercaRaggruppamenti
    ? available.filter((field) =>
        `${field.label} ${field.campo}`
          .toLocaleLowerCase()
          .includes(ricercaRaggruppamenti)
      )
    : available

  const markDirty = () => {
    setDirty(true)
    setError('')
  }

  /** Sposta una colonna selezionata di un posto su o giù: l'ordine dell'array è quello di visualizzazione ed export. */
  const spostaColonna = (indice: number, direzione: -1 | 1) => {
    setColumns((correnti) => {
      const destinazione = indice + direzione
      if (destinazione < 0 || destinazione >= correnti.length) return correnti
      const nuove = [...correnti]
      ;[nuove[indice], nuove[destinazione]] = [nuove[destinazione], nuove[indice]]
      return nuove
    })
    markDirty()
  }

  const spostaColonnaRisultato = (indice: number, direzione: -1 | 1) => {
    setResultOrder((correnti) => {
      const nuove = normalizzaOrdine(correnti, resultFields)
      const destinazione = indice + direzione
      if (destinazione < 0 || destinazione >= nuove.length) return correnti
      ;[nuove[indice], nuove[destinazione]] = [nuove[destinazione], nuove[indice]]
      return nuove
    })
    markDirty()
  }

  const selectRoot = (value: string) => {
    const [tipo, id] = value.split(':')
    setRoot({ tipo, oggettoId: id ? Number(id) : null })
    setJoins([])
    setColumnSearch('')
    setGroupSearch('')
    setColumns([
      {
        istanza: 'radice',
        campo:
          tipo === 'azienda'
            ? 'ragioneSociale'
            : tipo === 'contatto'
              ? 'nomeCompleto'
              : 'titolo',
      },
    ])
    setFilters([])
    setSort([])
    setGroups([])
    setResultOrder([])
    setMeasures([])
    setConditions([])
    markDirty()
  }

  const joinOptions = (n: { id: string; node: Nodo }) => {
    const options: {
      label: string
      core: string | null
      relazioneId: number | null
      inversa: boolean
    }[] = []
    if (n.node.tipo === 'azienda')
      options.push({
        label: t('report.contactsOfCompany'),
        core: 'contatti',
        relazioneId: null,
        inversa: true,
      })
    if (n.node.tipo === 'contatto')
      options.push({
        label: t('report.companyOfContact'),
        core: 'azienda',
        relazioneId: null,
        inversa: false,
      })
    for (const relation of relations) {
      if (
        relation.sorgenteTipo === n.node.tipo &&
        relation.sorgenteOggettoId === n.node.oggettoId
      )
        options.push({
          label: `${relation.etichetta} (N:1)`,
          relazioneId: relation.id,
          core: null,
          inversa: false,
        })
      if (
        relation.destinazioneTipo === n.node.tipo &&
        relation.destinazioneOggettoId === n.node.oggettoId
      )
        options.push({
          label: `${relation.etichettaInversa} (1:N)`,
          relazioneId: relation.id,
          core: null,
          inversa: true,
        })
    }
    return options
  }

  const addJoin = (
    node: { id: string; node: Nodo },
    option: ReturnType<typeof joinOptions>[number]
  ) => {
    if (
      joins.length >= 2 ||
      (joins.filter((j) => j.inversa).length && option.inversa)
    )
      return toast.error(t('report.oneToManyLimit'))
    setJoins([
      ...joins,
      {
        id: `collegato${joins.length + 1}`,
        da: node.id,
        relazioneId: option.relazioneId,
        core: option.core,
        inversa: option.inversa,
        opzionale: true,
      },
    ])
    markDirty()
  }

  const aggregato = groups.length > 0 || measures.length > 0
  const resultFields = [
    ...groups,
    ...measures.map((_, i) => ({ istanza: 'misura', campo: `m${i}` })),
  ]
  const orderedResultFields = normalizzaOrdine(resultOrder, resultFields)
  // Con raggruppamento o misure il risultato mostra i campi raggruppati e le misure: le colonne non si inviano.
  const sortable = aggregato
    ? available.filter((f) => groups.some((g) => g.istanza === f.istanza && g.campo === f.campo))
    : available
  const aggiornaMisura = (i: number, patch: Partial<Misura>) => {
    setMeasures(measures.map((x, j) => (j === i ? { ...x, ...patch } : x)))
    markDirty()
  }
  // Le misure si ordinano come i campi: l'indice punta alla misura in `measures`. Rimuoverne una sposta gli indici successivi.
  const sortValue = (s: Ordine) => (haMisura(s) ? `misura:${s.misura}` : `${s.istanza}:${s.campo}`)
  const fnLabel: Record<Misura['funzione'], string> = {
    count: t('report.fnCount'),
    sum: t('report.fnSum'),
    avg: t('report.fnAvg'),
    min: t('report.fnMin'),
    max: t('report.fnMax'),
    contattiAzienda: t('report.fnContattiAzienda'),
  }
  const misuraLabel = (m: Misura) => {
    const campo = available.find((f) => f.istanza === m.istanza && f.campo === m.campo)
    return campo ? `${fnLabel[m.funzione]} · ${campo.label}` : fnLabel[m.funzione]
  }
  const sortOptions = [
    ...sortable.map((field) => ({
      value: `${field.istanza}:${field.campo}`,
      label: field.label,
    })),
    ...measures.map((misura, i) => ({
      value: `misura:${i}`,
      label: misuraLabel(misura),
    })),
  ]
  const ordineDaValore = (value: string): Ordine | null => {
    if (value.startsWith('misura:')) {
      const misura = Number(value.slice('misura:'.length))
      return Number.isInteger(misura) && measures[misura]
        ? { misura, desc: false }
        : null
    }
    const field = sortable.find((item) => `${item.istanza}:${item.campo}` === value)
    return field ? { istanza: field.istanza, campo: field.campo, desc: false } : null
  }
  const spostaOrdinamento = (indice: number, direzione: -1 | 1) => {
    setSort((correnti) => {
      const destinazione = indice + direzione
      if (destinazione < 0 || destinazione >= correnti.length) return correnti
      const nuovi = [...correnti]
      ;[nuovi[indice], nuovi[destinazione]] = [nuovi[destinazione], nuovi[indice]]
      return nuovi
    })
    markDirty()
  }
  const risultatoLabel = (field: Field) => {
    if (field.istanza === 'misura') {
      const misura = measures[Number(field.campo.slice(1))]
      return misura ? misuraLabel(misura) : t('report.fnCount')
    }
    return available.find((f) => f.istanza === field.istanza && f.campo === field.campo)?.label ?? field.campo
  }
  const rimuoviMisura = (i: number) => {
    setMeasures(measures.filter((_, j) => j !== i))
    setResultOrder((correnti) => correnti.flatMap((field) => {
      if (field.istanza !== 'misura') return [field]
      const indice = Number(field.campo.slice(1))
      if (!Number.isInteger(indice) || indice === i) return []
      return [{ ...field, campo: `m${indice > i ? indice - 1 : indice}` }]
    }))
    // Le condizioni sulla misura rimossa decadono; quelle sulle misure successive scalano di un posto.
    setConditions(
      conditions.flatMap((c) => (c.misura === i ? [] : [{ ...c, misura: c.misura > i ? c.misura - 1 : c.misura }]))
    )
    setSort(
      sort.flatMap((s) =>
        !haMisura(s) ? [s] : s.misura === i ? [] : [{ ...s, misura: s.misura > i ? s.misura - 1 : s.misura }]
      )
    )
    markDirty()
  }

  const spec: Spec = {
    radice: root,
    join: joins,
    colonne: aggregato ? [] : columns,
    filtri: filters,
    ordinamento: sort,
    raggruppamento: groups,
    ordineRisultato: aggregato ? orderedResultFields : [],
    misure: measures,
    condizioni: aggregato ? conditions : [],
  }

  const save = async () => {
    if (!name.trim()) return toast.error(t('report.nameRequired'))
    setBusy(true)
    try {
      const body = { nome: name, condiviso: shared, definizione: spec }
      const response =
        savedId && loadedOwnerId === me?.id
          ? await api.put<SavedReport>(`/report/${savedId}`, body)
          : await api.post<SavedReport>('/report', body)
      const saved = response.data
      setSavedId(saved.id)
      setLoadedOwnerId(saved.ownerId)
      setDirty(false)
      qc.invalidateQueries({ queryKey: ['report-salvati'] })
      qc.setQueryData(['report', saved.id], saved)
      toast.success(t('report.savedToast'))
      navigate({ to: '/report/$id', params: { id: String(saved.id) } })
    } catch (e) {
      setError(errorMessage(e))
      toast.error(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  const remove = async () => {
    if (
      !savedId ||
      loadedOwnerId !== me?.id ||
      !confirm(t('report.confirmDelete'))
    )
      return
    try {
      await api.delete(`/report/${savedId}`)
      qc.invalidateQueries({ queryKey: ['report-salvati'] })
      qc.removeQueries({ queryKey: ['report', savedId] })
      toast.success(t('report.deleted'))
      navigate({ to: '/report' })
    } catch (e) {
      toast.error(errorMessage(e))
    }
  }

  if (invalidId) return <DesignError message={t('report.invalid')} />
  if (!isNew && detailQuery.isLoading) return <DesignLoading />
  if (!isNew && detailQuery.error)
    return <DesignError message={errorMessage(detailQuery.error)} />

  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-7 [&>*]:min-w-0'>
        <div className='flex flex-wrap items-start justify-between gap-4'>
          <div className='grid gap-2'>
            <Link
              to='/report'
              className='flex w-fit items-center gap-1.5 text-sm text-muted-foreground transition-colors hover:text-foreground'
            >
              <ArrowLeft className='size-4' aria-hidden />
              {t('report.all')}
            </Link>
            <div>
              <h1 className='text-[1.85rem] leading-[1.08] font-semibold tracking-[-0.035em] text-balance'>
                {isNew ? t('report.designNew') : t('report.designEdit')}
              </h1>
              <p className='mt-1 max-w-2xl text-sm text-muted-foreground'>
                {t('report.designDescription')}
              </p>
            </div>
          </div>
          <div className='flex w-full flex-wrap items-center gap-2'>
            {savedId && <PulsanteEsporta url={`/report/${savedId}/esporta`} />}
            {savedId && !dirty && (
              <Button variant='outline' asChild>
                <Link to='/report/$id' params={{ id: String(savedId) }}>
                  <Eye />
                  {t('report.openVisualization')}
                </Link>
              </Button>
            )}
            <Button
              onClick={() => void save()}
              disabled={busy || !name.trim() || !(aggregato || columns.length)}
            >
              <Save />
              {busy ? t('report.saving') : t('report.save')}
            </Button>
            <Button variant='ghost' asChild>
              <Link to='/report'>{t('common.cancel')}</Link>
            </Button>
            {savedId && loadedOwnerId === me?.id && (
              <Button
                variant='ghost'
                className='ml-auto text-muted-foreground hover:text-destructive'
                onClick={() => void remove()}
              >
                <Trash2 />
                {t('report.delete')}
              </Button>
            )}
          </div>
        </div>

        <section
          className='overflow-hidden rounded-lg border bg-card'
          aria-label={t('report.settingsAria')}
        >
          <header className='flex flex-wrap items-start justify-between gap-3 border-b bg-table-header px-5 py-3.5'>
            <div className='min-w-0'>
              <h2 className='flex items-center gap-2 text-base font-semibold'>
                <Settings2 className='size-4 text-muted-foreground' aria-hidden />
                {t('report.settings')}
              </h2>
              <p className='mt-0.5 text-sm text-muted-foreground'>
                {t('report.settingsDescription')}
              </p>
            </div>
            {savedId && (
              <Badge variant={dirty ? 'outline' : 'secondary'}>
                {dirty ? t('report.unsavedChanges') : t('report.saved')}
              </Badge>
            )}
          </header>
          <div className='grid gap-4 p-5 sm:grid-cols-[minmax(0,28rem)_auto] sm:items-end'>
            <div className='grid gap-1.5'>
              <Label htmlFor='report-name'>{t('report.name')}</Label>
              <Input
                id='report-name'
                value={name}
                onChange={(e) => {
                  setName(e.target.value)
                  markDirty()
                }}
                placeholder={t('report.namePlaceholder')}
              />
            </div>
            <label className='flex items-center gap-2 pb-2 text-sm'>
              <Switch
                checked={shared}
                onCheckedChange={(value) => {
                  setShared(value)
                  markDirty()
                }}
              />
              {t('report.shareReadOnly')}
            </label>
          </div>
        </section>

        {catalogQuery.error && (
          <Alert variant='destructive'>
            <AlertDescription>
              {t('report.catalogError', {
                error: errorMessage(catalogQuery.error),
              })}
            </AlertDescription>
          </Alert>
        )}
        {error && (
          <Alert variant='destructive'>
            <AlertDescription>{error}</AlertDescription>
          </Alert>
        )}

        <div className='grid min-w-0 gap-5'>
            <section className='overflow-hidden rounded-lg border bg-card'>
              <header className='flex flex-wrap items-start justify-between gap-3 border-b bg-table-header px-5 py-3.5'>
                <div className='min-w-0'>
                  <h2 className='flex flex-wrap items-center gap-2 text-base font-semibold'>
                    <ChartColumnIncreasing className='size-4 text-muted-foreground' aria-hidden />
                    {t('report.structure')}
                  </h2>
                  <p className='mt-0.5 text-sm text-muted-foreground'>{t('report.structureDescription')}</p>
                </div>
              </header>
              <div className='grid gap-4 p-5'>
                <div className='grid max-w-sm gap-1.5'>
                  <Label htmlFor='report-radice'>
                    {t('report.startingObject')}
                  </Label>
                  <Select value={reportKey(root)} onValueChange={selectRoot}>
                    <SelectTrigger id='report-radice'>
                      <SelectValue />
                    </SelectTrigger>
                    <SelectContent>
                      {[
                        { tipo: 'azienda', oggettoId: null },
                        { tipo: 'contatto', oggettoId: null },
                        ...objects.map((o) => ({
                          tipo: 'oggetto',
                          oggettoId: o.id,
                        })),
                      ].map((node) => (
                        <SelectItem
                          key={reportKey(node)}
                          value={reportKey(node)}
                        >
                          {nodeOption(node, objects, t)}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                </div>
                <div className='grid gap-3 sm:grid-cols-2 lg:grid-cols-3'>
                  {nodes.map((node, index) => (
                    <div
                      key={node.id}
                      className='grid gap-3 rounded-lg border bg-muted/20 p-3 text-sm'
                    >
                      <div className='flex items-center justify-between gap-2'>
                        <span className='font-medium'>
                          {index + 1}. {nodeOption(node.node, objects, t)}
                        </span>
                        {index > 0 && (
                          <Badge variant='outline'>{t('report.linked')}</Badge>
                        )}
                      </div>
                      {index > 0 && (
                        <label className='flex items-start gap-2 text-xs leading-5 text-muted-foreground'>
                          <Switch
                            className='mt-0.5 scale-90'
                            checked={joins[index - 1].opzionale}
                            onCheckedChange={(value) => {
                              setJoins(
                                joins.map((join, at) =>
                                  at === index - 1
                                    ? { ...join, opzionale: value }
                                    : join
                                )
                              )
                              markDirty()
                            }}
                          />
                          {t('report.includeUnrelated')}
                        </label>
                      )}
                      {joins.length < 2 && (
                        <Select
                          onValueChange={(value) => {
                            const option = joinOptions(node)[Number(value)]
                            if (option) addJoin(node, option)
                          }}
                        >
                          <SelectTrigger
                            className='w-full'
                            aria-label={t('report.addRelationship')}
                          >
                            <SelectValue
                              placeholder={t('report.addRelationship')}
                            />
                          </SelectTrigger>
                          <SelectContent>
                            {joinOptions(node).map((option, index_) => (
                              <SelectItem key={index_} value={String(index_)}>
                                {option.label}
                              </SelectItem>
                            ))}
                          </SelectContent>
                        </Select>
                      )}
                    </div>
                  ))}
                </div>
                {joins.length > 0 && (
                  <Button
                    variant='ghost'
                    size='sm'
                    className='w-fit text-muted-foreground'
                    onClick={() => {
                      const removed = joins[joins.length - 1].id
                      setJoins(joins.slice(0, -1))
                      setColumns(
                        columns.filter((column) => column.istanza !== removed)
                      )
                      setFilters(
                        filters.filter((filter) => filter.istanza !== removed)
                      )
                      setSort(sort.filter((item) => item.istanza !== removed))
                      markDirty()
                    }}
                  >
                    <Trash2 />
                    {t('report.removeLastRelationship')}
                  </Button>
                )}
              </div>
            </section>

            <section className='overflow-hidden rounded-lg border bg-card'>
              <header className='flex flex-wrap items-start justify-between gap-3 border-b bg-table-header px-5 py-3.5'>
                <div className='min-w-0'>
                  {aggregato ? (
                    <>
                      <h2 className='flex flex-wrap items-center gap-2 text-base font-semibold'>
                        <ChartColumnIncreasing className='size-4 text-muted-foreground' aria-hidden />
                        {t('report.resultOrder')}
                        <Badge variant='outline'>{orderedResultFields.length}</Badge>
                      </h2>
                      <p className='mt-0.5 text-sm text-muted-foreground'>{t('report.resultOrderDescription')}</p>
                    </>
                  ) : (
                    <>
                      <h2 className='flex flex-wrap items-center gap-2 text-base font-semibold'>
                        <ChartColumnIncreasing className='size-4 text-muted-foreground' aria-hidden />
                        {t('report.columns')}
                        <Badge variant='outline'>{columns.length}/20</Badge>
                      </h2>
                      <p className='mt-0.5 text-sm text-muted-foreground'>{t('report.columnsDescription')}</p>
                    </>
                  )}
                </div>
              </header>
              <div className='p-5'>
                {aggregato ? (
                  <ol className='grid gap-1 rounded-lg border bg-muted/10 p-2'>
                    {orderedResultFields.map((field, indice) => (
                      <li
                        key={chiaveCampo(field)}
                        className='flex items-center gap-2 rounded-md px-2 py-1.5 text-sm'
                      >
                        <span className='w-6 shrink-0 text-right font-mono text-xs text-muted-foreground'>
                          {indice + 1}
                        </span>
                        <span className='min-w-0 flex-1 truncate'>{risultatoLabel(field)}</span>
                        <Button
                          variant='ghost'
                          size='icon'
                          className='size-7'
                          onClick={() => spostaColonnaRisultato(indice, -1)}
                          disabled={indice === 0}
                          aria-label={t('report.columnMoveUp')}
                          title={t('report.columnMoveUp')}
                        >
                          <ArrowUp />
                        </Button>
                        <Button
                          variant='ghost'
                          size='icon'
                          className='size-7'
                          onClick={() => spostaColonnaRisultato(indice, 1)}
                          disabled={indice === orderedResultFields.length - 1}
                          aria-label={t('report.columnMoveDown')}
                          title={t('report.columnMoveDown')}
                        >
                          <ArrowDown />
                        </Button>
                      </li>
                    ))}
                  </ol>
                ) : (
                  <>
                <div className='mb-3 max-w-md'>
                  <Label htmlFor='report-columns-search' className='sr-only'>
                    {t('report.columnsSearchAria')}
                  </Label>
                  <Input
                    id='report-columns-search'
                    type='search'
                    value={columnSearch}
                    onChange={(e) => setColumnSearch(e.target.value)}
                    placeholder={t('report.columnsSearch')}
                    aria-label={t('report.columnsSearchAria')}
                  />
                </div>
                <div className='grid max-h-72 gap-1 overflow-y-auto rounded-lg border bg-muted/10 p-2 sm:grid-cols-2 lg:grid-cols-3'>
                  {availableColumns.map((field) => {
                    const checked = columns.some(
                      (column) =>
                        column.istanza === field.istanza &&
                        column.campo === field.campo
                    )
                    return (
                      <label
                        key={`${field.istanza}.${field.campo}`}
                        className={`flex cursor-pointer items-start gap-2 rounded-md px-2 py-2 text-sm transition-colors hover:bg-accent ${checked ? 'bg-accent/70' : ''}`}
                      >
                        <input
                          type='checkbox'
                          className='mt-0.5 accent-[var(--primary)]'
                          checked={checked}
                          onChange={() => {
                            setColumns(
                              checked
                                ? columns.filter(
                                    (column) =>
                                      column.istanza !== field.istanza ||
                                      column.campo !== field.campo
                                  )
                                : [
                                    ...columns,
                                    {
                                      istanza: field.istanza,
                                      campo: field.campo,
                                    },
                                  ]
                            )
                            markDirty()
                          }}
                          disabled={!checked && columns.length >= 20}
                        />
                        <span>{field.label}</span>
                      </label>
                    )
                  })}
                  {!available.length && (
                    <p className='col-span-full px-2 py-6 text-center text-sm text-muted-foreground'>
                      {t('report.selectObjectFields')}
                    </p>
                  )}
                  {available.length > 0 && !availableColumns.length && (
                    <p className='col-span-full px-2 py-6 text-center text-sm text-muted-foreground'>
                      {t('report.noMatchingFields')}
                    </p>
                  )}
                </div>
                <div className='mt-5'>
                  <h3 className='text-sm font-semibold'>{t('report.columnsOrder')}</h3>
                  <p className='mt-0.5 mb-2 text-sm text-muted-foreground'>{t('report.columnsOrderDescription')}</p>
                  {columns.length === 0 ? (
                    <p className='rounded-lg border border-dashed px-3 py-4 text-center text-sm text-muted-foreground'>
                      {t('report.columnsOrderEmpty')}
                    </p>
                  ) : (
                    <ol className='grid gap-1 rounded-lg border bg-muted/10 p-2'>
                      {columns.map((column, indice) => {
                        const etichetta =
                          available.find(
                            (field) => field.istanza === column.istanza && field.campo === column.campo
                          )?.label ?? column.campo
                        return (
                          <li
                            key={`${column.istanza}.${column.campo}`}
                            className='flex items-center gap-2 rounded-md px-2 py-1.5 text-sm'
                          >
                            <span className='w-6 shrink-0 text-right font-mono text-xs text-muted-foreground'>
                              {indice + 1}
                            </span>
                            <span className='min-w-0 flex-1 truncate'>{etichetta}</span>
                            <Button
                              variant='ghost'
                              size='icon'
                              className='size-7'
                              onClick={() => spostaColonna(indice, -1)}
                              disabled={indice === 0}
                              aria-label={t('report.columnMoveUp')}
                              title={t('report.columnMoveUp')}
                            >
                              <ArrowUp />
                            </Button>
                            <Button
                              variant='ghost'
                              size='icon'
                              className='size-7'
                              onClick={() => spostaColonna(indice, 1)}
                              disabled={indice === columns.length - 1}
                              aria-label={t('report.columnMoveDown')}
                              title={t('report.columnMoveDown')}
                            >
                              <ArrowDown />
                            </Button>
                          </li>
                        )
                      })}
                    </ol>
                  )}
                </div>
                  </>
                )}
              </div>
            </section>

            <section className='overflow-hidden rounded-lg border bg-card'>
              <header className='flex flex-wrap items-start justify-between gap-3 border-b bg-table-header px-5 py-3.5'>
                <div className='min-w-0'>
                  <h2 className='flex flex-wrap items-center gap-2 text-base font-semibold'>
                    <Filter className='size-4 text-muted-foreground' aria-hidden />
                    {t('report.filters')}
                  </h2>
                  <p className='mt-0.5 text-sm text-muted-foreground'>{t('report.filtersDescription')}</p>
                </div>
              </header>
              <div className='grid gap-4 p-5'>
                {filters.map((filter, index) => (
                  <Fragment key={index}>
                  {index > 0 && (
                    <div className='-my-1 flex items-center gap-3'>
                      <Select
                        value={filter.logica ?? 'and'}
                        onValueChange={(value) => {
                          setFilters(
                            filters.map((item, at) =>
                              at === index
                                ? { ...item, logica: value as 'and' | 'or' }
                                : item
                            )
                          )
                          markDirty()
                        }}
                      >
                        <SelectTrigger
                          className='h-8 w-20 font-medium'
                          aria-label={t('report.filterLogic')}
                        >
                          <SelectValue />
                        </SelectTrigger>
                        <SelectContent>
                          <SelectItem value='and'>{t('report.logic.and')}</SelectItem>
                          <SelectItem value='or'>{t('report.logic.or')}</SelectItem>
                        </SelectContent>
                      </Select>
                      <span className='h-px flex-1 bg-border' aria-hidden />
                    </div>
                  )}
                  <div
                    className='grid gap-3 rounded-lg border bg-muted/15 p-3 sm:grid-cols-[minmax(10rem,1.2fr)_minmax(8rem,0.8fr)_minmax(10rem,1fr)_auto] sm:items-end'
                  >
                    <div className='grid gap-1.5'>
                      <Label>{t('report.field')}</Label>
                      <Select
                        value={`${filter.istanza}:${filter.campo}`}
                        onValueChange={(value) => {
                          const field = available.find(
                            (item) => `${item.istanza}:${item.campo}` === value
                          )
                          if (!field) return
                          setFilters(
                            filters.map((item, at) =>
                              at === index
                                ? {
                                    istanza: field.istanza,
                                    campo: field.campo,
                                    op: 'eq',
                                    valore: '',
                                    logica: item.logica,
                                  }
                                : item
                            )
                          )
                          markDirty()
                        }}
                      >
                        <SelectTrigger>
                          <SelectValue />
                        </SelectTrigger>
                        <SelectContent>
                          {available.map((field) => (
                            <SelectItem
                              key={`${field.istanza}:${field.campo}`}
                              value={`${field.istanza}:${field.campo}`}
                            >
                              {field.label}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                    </div>
                    <div className='grid gap-1.5'>
                      <Label>{t('report.operator')}</Label>
                      <Select
                        value={filter.op}
                        onValueChange={(value) => {
                          setFilters(
                            filters.map((item, at) =>
                              at === index ? { ...item, op: value } : item
                            )
                          )
                          markDirty()
                        }}
                      >
                        <SelectTrigger>
                          <SelectValue />
                        </SelectTrigger>
                        <SelectContent>
                          {(
                            available.find(
                              (field) =>
                                field.istanza === filter.istanza &&
                                field.campo === filter.campo
                            )?.operatori ?? ['eq']
                          )
                            .filter((operator) =>
                              [
                                'eq',
                                'neq',
                                'contains',
                                'notContains',
                                'startsWith',
                                'gt',
                                'gte',
                                'lt',
                                'lte',
                                'isEmpty',
                                'isNotEmpty',
                              ].includes(operator)
                            )
                            .map((operator) => (
                              <SelectItem key={operator} value={operator}>
                                {t(`report.op.${operator}`)}
                              </SelectItem>
                            ))}
                        </SelectContent>
                      </Select>
                    </div>
                    {!['isEmpty', 'isNotEmpty'].includes(filter.op) && (
                      <div className='grid gap-1.5'>
                        <Label htmlFor={`report-filter-${index}`}>
                          {t('report.value')}
                        </Label>
                        {(() => {
                          const field = available.find(
                            (item) =>
                              item.istanza === filter.istanza &&
                              item.campo === filter.campo
                          )
                          const change = (value: string) => {
                            setFilters(
                              filters.map((item, at) =>
                                at === index ? { ...item, valore: value } : item
                              )
                            )
                            markDirty()
                          }
                          return field?.tipo === 'Data' || field?.tipo === 'DataOra' ? (
                            <ValoreDataRelativa
                              id={`report-filter-${index}`}
                              value={filter.valore}
                              onChange={change}
                              showLabel={false}
                            />
                          ) : field?.tipo === 'Booleano' ||
                            (field?.tipo === 'Lista' &&
                              !!field.opzioni?.length) ? (
                            <Select
                              value={filter.valore || undefined}
                              onValueChange={change}
                            >
                              <SelectTrigger id={`report-filter-${index}`}>
                                <SelectValue
                                  placeholder={t('objects.choose')}
                                />
                              </SelectTrigger>
                              <SelectContent>
                                {(field?.tipo === 'Booleano'
                                  ? ['true', 'false']
                                  : (field?.opzioni ?? [])
                                ).map((value) => (
                                  <SelectItem key={value} value={value}>
                                    {value === 'true'
                                      ? 'Sì'
                                      : value === 'false'
                                        ? 'No'
                                        : value}
                                  </SelectItem>
                                ))}
                              </SelectContent>
                            </Select>
                          ) : (
                            <Input
                              id={`report-filter-${index}`}
                              type={
                                field?.tipo === 'Data'
                                  ? 'date'
                                  : field?.tipo === 'Numero'
                                    ? 'number'
                                    : 'text'
                              }
                              step={
                                field?.tipo === 'Numero' ? 'any' : undefined
                              }
                              value={filter.valore}
                              onChange={(event) => change(event.target.value)}
                            />
                          )
                        })()}
                      </div>
                    )}
                    <Button
                      variant='ghost'
                      size='icon'
                      className='size-9 justify-self-end text-muted-foreground hover:text-destructive'
                      aria-label={t('report.removeFilter')}
                      onClick={() => {
                        setFilters(filters.filter((_, at) => at !== index))
                        markDirty()
                      }}
                    >
                      <Trash2 />
                    </Button>
                  </div>
                  </Fragment>
                ))}
                {usaFiltriInOr(filters) && (
                  <p className='rounded-md bg-muted/50 px-3 py-2 text-sm text-muted-foreground'>
                    {t('report.filterLogicHint')}
                  </p>
                )}
                {filters.some(
                  (filter) =>
                    filter.istanza !== 'radice' &&
                    joins.some(
                      (join) => join.id === filter.istanza && join.opzionale
                    )
                ) && (
                  <p className='rounded-md bg-muted/50 px-3 py-2 text-sm text-muted-foreground'>
                    {t('report.optionalFilterWarning')}
                  </p>
                )}
                <div className='flex flex-wrap items-center gap-3'>
                  <Button
                    variant='outline'
                    size='sm'
                    disabled={filters.length >= 20 || !available.length}
                    onClick={() => {
                      const first = available[0]
                      if (!first) return
                      setFilters([
                        ...filters,
                        {
                          istanza: first.istanza,
                          campo: first.campo,
                          op: 'eq',
                          valore: '',
                        },
                      ])
                      markDirty()
                    }}
                  >
                    <Plus />
                    {t('report.addFilter')}
                  </Button>
                  <div className='grid w-full gap-2'>
                    {!sort.length && (
                      <p className='text-sm text-muted-foreground'>{t('report.noSort')}</p>
                    )}
                    {sort.map((item, indice) => {
                      const valoreCorrente = sortValue(item)
                      const opzioni = sortOptions.filter((option) =>
                        option.value === valoreCorrente ||
                        !sort.some((other, otherIndex) => otherIndex !== indice && sortValue(other) === option.value)
                      )
                      return (
                        <div
                          key={`${valoreCorrente}:${indice}`}
                          className='grid gap-2 rounded-md border p-3 sm:grid-cols-[1.5rem_minmax(0,1fr)_10rem_auto_auto_auto] sm:items-center'
                        >
                          <span className='text-right font-mono text-xs text-muted-foreground'>
                            {indice + 1}
                          </span>
                          <Select
                            value={valoreCorrente}
                            onValueChange={(value) => {
                              const nuovo = ordineDaValore(value)
                              if (!nuovo) return
                              setSort((correnti) => correnti.map((corrente, i) => i === indice ? nuovo : corrente))
                              markDirty()
                            }}
                          >
                            <SelectTrigger className='w-full' aria-label={`${t('report.sortBy')} ${indice + 1}`}>
                              <SelectValue placeholder={t('report.sortBy')} />
                            </SelectTrigger>
                            <SelectContent>
                              {opzioni.map((option) => (
                                <SelectItem key={option.value} value={option.value}>
                                  {option.label}
                                </SelectItem>
                              ))}
                            </SelectContent>
                          </Select>
                          <Select
                            value={item.desc ? 'desc' : 'asc'}
                            onValueChange={(value) => {
                              setSort((correnti) => correnti.map((corrente, i) =>
                                i === indice ? { ...corrente, desc: value === 'desc' } : corrente
                              ))
                              markDirty()
                            }}
                          >
                            <SelectTrigger className='w-full' aria-label={`${t('report.sortDirection')} ${indice + 1}`}>
                              <SelectValue />
                            </SelectTrigger>
                            <SelectContent>
                              <SelectItem value='asc'>{t('report.ascending')}</SelectItem>
                              <SelectItem value='desc'>{t('report.descending')}</SelectItem>
                            </SelectContent>
                          </Select>
                          <Button
                            variant='ghost'
                            size='icon'
                            className='size-8'
                            onClick={() => spostaOrdinamento(indice, -1)}
                            disabled={indice === 0}
                            aria-label={t('report.sortMoveUp')}
                            title={t('report.sortMoveUp')}
                          >
                            <ArrowUp />
                          </Button>
                          <Button
                            variant='ghost'
                            size='icon'
                            className='size-8'
                            onClick={() => spostaOrdinamento(indice, 1)}
                            disabled={indice === sort.length - 1}
                            aria-label={t('report.sortMoveDown')}
                            title={t('report.sortMoveDown')}
                          >
                            <ArrowDown />
                          </Button>
                          <Button
                            variant='ghost'
                            size='icon'
                            className='size-8 text-muted-foreground hover:text-destructive'
                            onClick={() => {
                              setSort((correnti) => correnti.filter((_, i) => i !== indice))
                              markDirty()
                            }}
                            aria-label={t('report.sortRemove')}
                            title={t('report.sortRemove')}
                          >
                            <Trash2 />
                          </Button>
                        </div>
                      )
                    })}
                    <div>
                      <Button
                        variant='outline'
                        size='sm'
                        disabled={sort.length >= sortOptions.length}
                        onClick={() => {
                          const primoDisponibile = sortOptions.find((option) =>
                            !sort.some((item) => sortValue(item) === option.value)
                          )
                          if (!primoDisponibile) return
                          const nuovo = ordineDaValore(primoDisponibile.value)
                          if (!nuovo) return
                          setSort((correnti) => [...correnti, nuovo])
                          markDirty()
                        }}
                      >
                        <Plus />
                        {t('report.addSort')}
                      </Button>
                    </div>
                  </div>
                </div>
              </div>
            </section>
            <section className='overflow-hidden rounded-lg border bg-card'>
              <header className='flex flex-wrap items-start justify-between gap-3 border-b bg-table-header px-5 py-3.5'>
                <div className='min-w-0'>
                  <h2 className='flex flex-wrap items-center gap-2 text-base font-semibold'>
                    <Sigma className='size-4 text-muted-foreground' aria-hidden />
                    {t('report.groupingTitle')}
                      <Badge variant='outline'>{groups.length}/4 · {measures.length}/6</Badge>
                  </h2>
                  <p className='mt-0.5 text-sm text-muted-foreground'>{t('report.groupingDescription')}</p>
                </div>
              </header>
              <div className='grid gap-5 p-5'>
                {aggregato && (
                  <p className='text-sm text-muted-foreground'>{t('report.columnsIgnoredWhenGrouping')}</p>
                )}
                <div className='grid gap-2'>
                  <span className='text-sm font-medium'>{t('report.groupBy')}</span>
                  <div className='max-w-md'>
                    <Label htmlFor='report-group-search' className='sr-only'>
                      {t('report.groupSearchAria')}
                    </Label>
                    <Input
                      id='report-group-search'
                      type='search'
                      value={groupSearch}
                      onChange={(e) => setGroupSearch(e.target.value)}
                      placeholder={t('report.groupSearch')}
                      aria-label={t('report.groupSearchAria')}
                    />
                  </div>
                  <div className='grid max-h-64 gap-1 overflow-y-auto rounded-lg border bg-muted/10 p-2 sm:grid-cols-2 lg:grid-cols-3'>
                    {availableGroups.map((field) => {
                      const checked = groups.some((g) => g.istanza === field.istanza && g.campo === field.campo)
                      return (
                        <label
                          key={`g-${field.istanza}.${field.campo}`}
                          className={`flex cursor-pointer items-start gap-2 rounded-md px-2 py-2 text-sm transition-colors hover:bg-accent ${checked ? 'bg-accent/70' : ''}`}
                        >
                          <input
                            type='checkbox'
                            className='mt-0.5 accent-[var(--primary)]'
                            checked={checked}
                            disabled={!checked && groups.length >= 4}
                            onChange={() => {
                              const key = chiaveCampo(field)
                              const nuoviGruppi = checked
                                ? groups.filter((g) => chiaveCampo(g) !== key)
                                : [...groups, { istanza: field.istanza, campo: field.campo }]
                              setGroups(nuoviGruppi)
                              if (checked) setResultOrder((current) => current.filter((item) => chiaveCampo(item) !== key))
                              if (nuoviGruppi.length > 0 || measures.length > 0) {
                                setSort((current) => current.filter((item) =>
                                  haMisura(item) || nuoviGruppi.some((group) =>
                                    group.istanza === item.istanza && group.campo === item.campo
                                  )
                                ))
                              }
                              markDirty()
                            }}
                          />
                          <span className='grid gap-1'>
                            <span>{field.label}</span>
                            {checked && (field.tipo === 'Data' || field.tipo === 'DataOra') && (
                              <span className='flex items-center gap-1.5 text-xs text-muted-foreground'>
                                <input
                                  type='checkbox'
                                  className='accent-[var(--primary)]'
                                  checked={groups.find((g) => chiaveCampo(g) === chiaveCampo(field))?.soloData ?? false}
                                  onClick={(e) => e.stopPropagation()}
                                  onChange={(e) => {
                                    const key = chiaveCampo(field)
                                    setGroups(groups.map((g) => (chiaveCampo(g) === key ? { ...g, soloData: e.target.checked } : g)))
                                    markDirty()
                                  }}
                                />
                                {t('report.groupDateOnly')}
                              </span>
                            )}
                          </span>
                        </label>
                      )
                    })}
                    {available.length > 0 && !availableGroups.length && (
                      <p className='col-span-full px-2 py-6 text-center text-sm text-muted-foreground'>
                        {t('report.noMatchingFields')}
                      </p>
                    )}
                  </div>
                </div>
                <div className='grid gap-2'>
                  <span className='text-sm font-medium'>{t('report.measures')}</span>
                  {measures.length > 0 && (
                    <div className='grid grid-cols-[10rem_minmax(0,1fr)_auto] gap-2 text-xs text-muted-foreground'>
                      <span>{t('report.measureFunction')}</span>
                      <span>{t('report.measureField')}</span>
                      <span className='sr-only'>{t('report.removeMeasure')}</span>
                    </div>
                  )}
                  {measures.map((m, i) => {
                    const campi = m.funzione === 'count' ? available : available.filter((f) => f.tipo === 'Numero')
                    return (
                      <div key={i} className='grid grid-cols-[10rem_minmax(0,1fr)_auto] items-center gap-2'>
                        <Select
                          value={m.funzione}
                          onValueChange={(v) => {
                            const funzione = v as Misura['funzione']
                            if (funzione === 'contattiAzienda') {
                              aggiornaMisura(i, { funzione, istanza: undefined, campo: undefined })
                              return
                            }
                            const campo = funzione !== 'count' && !m.campo ? campi.find((f) => f.tipo === 'Numero') : undefined
                            aggiornaMisura(i, campo ? { funzione, istanza: campo.istanza, campo: campo.campo } : { funzione, istanza: m.istanza, campo: m.campo })
                          }}
                        >
                          <SelectTrigger className='w-full' aria-label={t('report.measureFunction')}>
                            <SelectValue />
                          </SelectTrigger>
                          <SelectContent>
                            <SelectItem value='count'>{t('report.fnCount')}</SelectItem>
                            <SelectItem value='sum'>{t('report.fnSum')}</SelectItem>
                            <SelectItem value='avg'>{t('report.fnAvg')}</SelectItem>
                            <SelectItem value='min'>{t('report.fnMin')}</SelectItem>
                            <SelectItem value='max'>{t('report.fnMax')}</SelectItem>
                            <SelectItem value='contattiAzienda'>{t('report.fnContattiAzienda')}</SelectItem>
                          </SelectContent>
                        </Select>
                        {m.funzione === 'contattiAzienda' ? (
                          <span className='text-sm text-muted-foreground'>{t('report.allCompanyContacts')}</span>
                        ) : (
                        <Select
                          value={m.campo ? `${m.istanza}:${m.campo}` : '_'}
                          onValueChange={(v) => {
                            const campo = campi.find((f) => `${f.istanza}:${f.campo}` === v)
                            aggiornaMisura(i, campo ? { istanza: campo.istanza, campo: campo.campo } : { istanza: undefined, campo: undefined })
                          }}
                        >
                          <SelectTrigger className='w-full' aria-label={t('report.measureField')}>
                            <SelectValue />
                          </SelectTrigger>
                          <SelectContent>
                            {m.funzione === 'count' && <SelectItem value='_'>{t('report.allRows')}</SelectItem>}
                            {campi.map((f) => (
                              <SelectItem key={`${f.istanza}:${f.campo}`} value={`${f.istanza}:${f.campo}`}>
                                {f.label}
                              </SelectItem>
                            ))}
                          </SelectContent>
                        </Select>
                        )}
                        <Button
                          variant='ghost'
                          size='icon'
                          aria-label={t('report.removeMeasure')}
                          onClick={() => rimuoviMisura(i)}
                        >
                          <X />
                        </Button>
                      </div>
                    )
                  })}
                  <div>
                    <Button
                      variant='outline'
                      size='sm'
                      disabled={measures.length >= 6}
                      onClick={() => {
                        setMeasures([...measures, { funzione: 'count' }])
                        setSort((current) => current.filter((item) =>
                          haMisura(item) || groups.some((group) =>
                            group.istanza === item.istanza && group.campo === item.campo
                          )
                        ))
                        markDirty()
                      }}
                    >
                      <Plus />
                      {t('report.addMeasure')}
                    </Button>
                  </div>
                </div>
                {measures.length > 0 && (
                  <div className='grid gap-2'>
                    <span className='text-sm font-medium'>{t('report.conditions')}</span>
                    <p className='text-xs text-muted-foreground'>{t('report.conditionsHint')}</p>
                    {conditions.map((c, i) => {
                      const aggiorna = (patch: Partial<CondizioneMisura>) => {
                        setConditions(conditions.map((x, j) => (j === i ? { ...x, ...patch } : x)))
                        markDirty()
                      }
                      return (
                        <div key={i} className='grid grid-cols-[minmax(0,1fr)_9rem_8rem_auto] items-center gap-2'>
                          <Select value={String(c.misura)} onValueChange={(v) => aggiorna({ misura: Number(v) })}>
                            <SelectTrigger className='w-full' aria-label={t('report.conditionMeasure')}>
                              <SelectValue />
                            </SelectTrigger>
                            <SelectContent>
                              {measures.map((m, k) => (
                                <SelectItem key={k} value={String(k)}>
                                  {misuraLabel(m)}
                                </SelectItem>
                              ))}
                            </SelectContent>
                          </Select>
                          <Select value={c.op} onValueChange={(v) => aggiorna({ op: v as CondizioneMisura['op'] })}>
                            <SelectTrigger className='w-full' aria-label={t('report.conditionOperator')}>
                              <SelectValue />
                            </SelectTrigger>
                            <SelectContent>
                              <SelectItem value='gt'>{t('report.opGt')}</SelectItem>
                              <SelectItem value='gte'>{t('report.opGte')}</SelectItem>
                              <SelectItem value='lt'>{t('report.opLt')}</SelectItem>
                              <SelectItem value='lte'>{t('report.opLte')}</SelectItem>
                              <SelectItem value='eq'>{t('report.opEq')}</SelectItem>
                              <SelectItem value='neq'>{t('report.opNeq')}</SelectItem>
                            </SelectContent>
                          </Select>
                          <Input
                            type='number'
                            aria-label={t('report.conditionValue')}
                            value={Number.isFinite(c.valore) ? c.valore : ''}
                            onChange={(e) => aggiorna({ valore: e.target.value === '' ? Number.NaN : Number(e.target.value) })}
                          />
                          <Button
                            variant='ghost'
                            size='icon'
                            aria-label={t('report.removeCondition')}
                            onClick={() => {
                              setConditions(conditions.filter((_, j) => j !== i))
                              markDirty()
                            }}
                          >
                            <X />
                          </Button>
                        </div>
                      )
                    })}
                    <div>
                      <Button
                        variant='outline'
                        size='sm'
                        disabled={conditions.length >= 6}
                        onClick={() => {
                          setConditions([...conditions, { misura: 0, op: 'gt', valore: 1 }])
                          markDirty()
                        }}
                      >
                        <Plus />
                        {t('report.addCondition')}
                      </Button>
                    </div>
                  </div>
                )}
              </div>
            </section>
        </div>
      </Main>
    </>
  )
}

function DesignLoading() {
  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-6'>
        <Skeleton className='h-5 w-32' />
        <Skeleton className='h-16 w-2/3' />
        <Skeleton className='h-32 w-full rounded-xl' />
        <div className='grid gap-5 xl:grid-cols-[minmax(0,1fr)_18rem]'>
          <div className='grid gap-5'>
            <Skeleton className='h-72 w-full rounded-xl' />
            <Skeleton className='h-64 w-full rounded-xl' />
          </div>
          <Skeleton className='h-72 w-full rounded-xl' />
        </div>
      </Main>
    </>
  )
}

function DesignError({ message }: { message: string }) {
  const { t } = useI18n()
  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-6'>
        <Alert variant='destructive'>
          <AlertDescription>{message}</AlertDescription>
        </Alert>
        <Link to='/report' className='text-sm text-primary hover:underline'>
          {t('report.back')}
        </Link>
      </Main>
    </>
  )
}

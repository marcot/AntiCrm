import { useState } from 'react'
import {
  keepPreviousData,
  useQuery,
  useMutation,
  useQueryClient,
} from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
  Download,
  Pencil,
  Plus,
  Search,
  Trash2,
  Upload,
} from 'lucide-react'
import { toast } from 'sonner'
import { useMe } from '@/stores/auth-store'
import { api, errorMessage } from '@/lib/api'
import { formatDataOra, formatNumero } from '@/lib/format'
import { scaricaBlob } from '@/features/entita/export'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Textarea } from '@/components/ui/textarea'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'

type Voce = {
  id: number
  livello: 'Contatto' | 'Azienda'
  motivo: 'Cliente' | 'Partner' | 'Concorrente' | 'Altro'
  valore: string | null
  note: string | null
  origine: string
  contattoId: number | null
  aziendaId: number | null
  createdAt: string
  updatedAt: string
  rimossaIl: string | null
  rimossaDa: string | null
  motivoRimozione: string | null
  collegato?: string | null
  /** Ragione sociale o nome salvati con la voce (solo Admin): servono a ritrovarla cercando per nome. */
  nome?: string | null
  tipoLista: 'Business'
}

type Consenso = {
  id: number
  soggetto: string
  emailNormalizzata: string | null
  concesso: boolean
  registratoIl: string
  verificatoIl: string | null
  revocatoIl: string | null
  fonte: string
  modulo: string | null
  finalita: string
  informativa: string
  submissionId: string | null
  richiedeDoubleOptIn?: boolean
  proiezioni: Proiezione[]
  /** Il DTO distingue questi due casi tramite i filtri dell'endpoint, non tramite il singolo record. */
  statoRegistrato?: 'pending' | 'negato'
}

type Proiezione = {
  id?: number
  valoreHash?: string
  livello?: 'Contatto' | 'Azienda'
  consensoId?: number | null
  finalitaTrattamentoId: number | null
  origine?: string
  generataIl: string
  scadeIl: string
  rimossaIl: string | null
  rimossaDa?: string | null
  motivoRimozione?: string | null
}

type EmailEsclusa = {
  id: number
  email: string
  contattoId: number | null
  contattoNome: string | null
  contattoCognome: string | null
  aziendaId: number | null
  azienda: string | null
  creataIl: string
  decisaIl: string | null
  decisaDa: string | null
}

type EmailEsclusePagina = {
  totale: number
  righe: EmailEsclusa[]
}

type StatoBusiness = 'attive' | 'rimosse' | 'tutte'
/** Vista della lista Business: solo le voci collegate a un'Azienda o un Contatto esistenti, o tutte. */
type VistaEsclusione = 'collegate' | 'tutte'
type StatoConsenso = 'tutti' | 'attivo' | 'revocato' | 'pending' | 'negato'
type Pannello = 'business' | 'email' | 'consensi' | 'gdpr'
type Traduci = (
  key: string,
  variables?: Record<string, string | number>
) => string

const MOTIVI = ['Cliente', 'Partner', 'Concorrente', 'Altro'] as const

/** Intestazione di pannello: titolo, riga di stato e azioni a destra, sulla fascia della tabella. */
const FASCIA_PANNELLO =
  'flex flex-wrap items-center gap-3 border-b border-border bg-table-header px-5 py-3.5'

/** Ricerca case-insensitive: la voce passa se uno dei campi contiene il testo cercato. */
function corrispondeRicerca(
  cerca: string,
  campi: (string | null | undefined)[]
) {
  return !cerca || campi.some((c) => (c ?? '').toLowerCase().includes(cerca))
}

const DIMENSIONI_PAGINA = [25, 50, 100]

/**
 * Paginazione sulle righe già caricate e filtrate: l'API non pagina lato server (restituisce fino a 1000 righe),
 * quindi la pagina si taglia qui. Cambiare la dimensione riporta alla prima pagina.
 */
function usePaginazione<T>(righe: T[]) {
  const [pagina, setPagina] = useState(1)
  const [dimensione, setDimensione] = useState(25)
  const ultima = Math.max(1, Math.ceil(righe.length / dimensione))
  const corrente = Math.min(pagina, ultima)
  return {
    visibili: righe.slice((corrente - 1) * dimensione, corrente * dimensione),
    pagina: corrente,
    ultima,
    dimensione,
    totale: righe.length,
    setPagina,
    setDimensione: (d: number) => {
      setDimensione(d)
      setPagina(1)
    },
  }
}

function PaginazioneLista({
  pag,
  t,
}: {
  pag: {
    pagina: number
    ultima: number
    dimensione: number
    totale: number
    setPagina: (p: number) => void
    setDimensione: (d: number) => void
  }
  t: Traduci
}) {
  const { pagina, ultima, dimensione, totale, setPagina, setDimensione } = pag
  const da = totale === 0 ? 0 : (pagina - 1) * dimensione + 1
  const a = Math.min(pagina * dimensione, totale)
  return (
    <nav
      aria-label={t('list.pagination')}
      className='flex flex-wrap items-center justify-between gap-3 border-t border-border px-5 py-2.5 text-sm'
    >
      <div className='flex items-center gap-2 text-muted-foreground'>
        <span>{t('list.rowsPerPage')}</span>
        <Select
          value={String(dimensione)}
          onValueChange={(v) => setDimensione(Number(v))}
        >
          <SelectTrigger size='sm' className='w-20'>
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {DIMENSIONI_PAGINA.map((d) => (
              <SelectItem key={d} value={String(d)}>
                {d}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </div>
      <div className='flex items-center gap-1'>
        <span className='me-2 text-muted-foreground tabular-nums'>
          {t('list.range', {
            from: formatNumero(da),
            to: formatNumero(a),
            count: formatNumero(totale),
          })}
        </span>
        <Button
          variant='ghost'
          size='icon'
          className='size-8'
          disabled={pagina <= 1}
          onClick={() => setPagina(1)}
          aria-label={t('list.firstPage')}
          title={t('list.firstPage')}
        >
          <ChevronsLeft />
        </Button>
        <Button
          variant='ghost'
          size='icon'
          className='size-8'
          disabled={pagina <= 1}
          onClick={() => setPagina(pagina - 1)}
          aria-label={t('list.previousPage')}
          title={t('list.previousPage')}
        >
          <ChevronLeft />
        </Button>
        <Button
          variant='ghost'
          size='icon'
          className='size-8'
          disabled={pagina >= ultima}
          onClick={() => setPagina(pagina + 1)}
          aria-label={t('list.nextPage')}
          title={t('list.nextPage')}
        >
          <ChevronRight />
        </Button>
        <Button
          variant='ghost'
          size='icon'
          className='size-8'
          disabled={pagina >= ultima}
          onClick={() => setPagina(ultima)}
          aria-label={t('list.lastPage')}
          title={t('list.lastPage')}
        >
          <ChevronsRight />
        </Button>
      </div>
    </nav>
  )
}

function CampoRicerca({
  value,
  onChange,
  t,
  placeholder,
}: {
  value: string
  onChange: (v: string) => void
  t: Traduci
  placeholder?: string
}) {
  const testoSegnaposto = placeholder ?? t('common.search')
  return (
    <div className='relative w-full sm:w-64'>
      <Search
        className='pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground'
        aria-hidden
      />
      <Input
        type='search'
        className='h-8 ps-8'
        aria-label={testoSegnaposto}
        placeholder={testoSegnaposto}
        value={value}
        onChange={(e) => onChange(e.target.value)}
      />
    </div>
  )
}

function scaricaEsempioCsv() {
  const csv = [
    'tipo;valore;motivo;note',
    'contatto;esempio@example.it;Cliente;contratto attivo',
    'azienda;01234567890;Concorrente;esempio',
  ].join('\n')
  const blob = new Blob(['﻿' + csv], {
    type: 'text/csv;charset=utf-8;',
  })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = 'esempio-esclusioni-business.csv'
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

function scaricaCsvTesto(csv: string, nome: string) {
  const blob = new Blob(['﻿' + csv], { type: 'text/csv;charset=utf-8;' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = nome
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

function etichettaMotivo(motivo: string, t: Traduci) {
  const chiavi: Record<string, string> = {
    Cliente: 'suppressionList.reason.customer',
    Partner: 'suppressionList.reason.partner',
    Concorrente: 'suppressionList.reason.competitor',
    Altro: 'suppressionList.reason.other',
  }
  return chiavi[motivo] ? t(chiavi[motivo]) : motivo
}

function etichettaOrigine(orig: string, t: Traduci) {
  const chiavi: Record<string, string> = {
    Manuale: 'suppressionList.origin.manual',
    Import: 'suppressionList.origin.import',
  }
  return chiavi[orig] ? t(chiavi[orig]) : orig
}

function statoConsenso(c: Consenso, t: Traduci) {
  if (c.revocatoIl) return t('consentRegistry.status.revoked')
  if (c.concesso) return t('consentRegistry.status.granted')
  if (c.statoRegistrato === 'negato') return t('consentRegistry.status.denied')
  if (c.statoRegistrato === 'pending')
    return t('consentRegistry.status.pending')
  return t('consentRegistry.status.unverified')
}

function statoProiezione(p: Proiezione, t: Traduci) {
  if (p.rimossaIl) return t('gdprExclusions.status.removed')
  if (new Date(p.scadeIl).getTime() <= Date.now()) {
    return t('gdprExclusions.status.expired')
  }
  return t('gdprExclusions.status.active')
}

async function esportaExcel(righe: Voce[], t: Traduci) {
  const intRow = [
    t('suppressionList.columnLevel'),
    t('suppressionList.columnKey'),
    t('suppressionList.columnReason'),
    t('suppressionList.columnSource'),
    t('suppressionList.columnStatus'),
    t('suppressionList.columnRemoval'),
    t('suppressionList.columnCreatedAt'),
    t('suppressionList.note'),
  ]
  const rows = righe.map((v) => [
    v.livello === 'Contatto'
      ? t('suppressionList.contact')
      : t('suppressionList.company'),
    v.valore ?? '',
    etichettaMotivo(v.motivo, t),
    etichettaOrigine(v.origine, t),
    v.rimossaIl
      ? t('suppressionList.removedOn', { date: formatDataOra(v.rimossaIl) })
      : t('suppressionList.activeSince', {
          date: formatDataOra(v.createdAt),
        }),
    v.rimossaIl
      ? `${v.motivoRimozione ?? ''} · ${v.rimossaDa ?? ''}`.trim()
      : '',
    formatDataOra(v.createdAt),
    v.note ?? '',
  ])
  const response = await api.post(
    '/black-list/export.xlsx',
    { intestazioni: intRow, righe: rows },
    { responseType: 'blob' }
  )
  scaricaBlob(
    response.data as Blob,
    `esclusioni-business-${new Date().toISOString().slice(0, 10)}.xlsx`
  )
}

/** Scheda del record a cui la voce si riferisce (Contatto o Azienda); senza record collegato (o non visibile) resta testo. */
function LinkRecord({
  voce,
  children,
}: {
  voce: Voce
  children: React.ReactNode
}) {
  const classe = 'underline-offset-4 hover:underline'
  if (voce.livello === 'Contatto' && voce.contattoId)
    return (
      <Link
        to='/contacts/$id'
        params={{ id: String(voce.contattoId) }}
        className={classe}
      >
        {children}
      </Link>
    )
  if (voce.livello === 'Azienda' && voce.aziendaId)
    return (
      <Link
        to='/companies/$id'
        params={{ id: String(voce.aziendaId) }}
        className={classe}
      >
        {children}
      </Link>
    )
  return <>{children}</>
}

function ListaBusiness({
  me,
  t,
}: {
  me: ReturnType<typeof useMe>
  t: Traduci
}) {
  const qc = useQueryClient()
  const [stato, setStato] = useState<StatoBusiness>('attive')
  const [inRimozione, setInRimozione] = useState<Voce | null>(null)
  const [inModifica, setInModifica] = useState<Voce | null>(null)
  const [ricerca, setRicerca] = useState('')
  // Predefinita: solo le voci il cui valore corrisponde a un'Azienda o un Contatto presenti nel database.
  const [vista, setVista] = useState<VistaEsclusione>('collegate')

  const voci = useQuery({
    queryKey: ['black-list', 'business', stato],
    queryFn: async () =>
      (await api.get<Voce[]>('/black-list', { params: { stato } })).data,
  })
  const invalida = () => qc.invalidateQueries({ queryKey: ['black-list'] })
  const esporta = useMutation({
    mutationFn: (righe: Voce[]) => esportaExcel(righe, t),
    onError: (e) => toast.error(errorMessage(e)),
  })
  const rimuovi = useMutation({
    mutationFn: async ({ id, motivo: m }: { id: number; motivo: string }) =>
      api.post(`/black-list/${id}/rimuovi`, { motivo: m }),
    onSuccess: () => {
      toast.success(t('suppressionList.removedToast'))
      setInRimozione(null)
      invalida()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const modifica = useMutation({
    mutationFn: async (dati: {
      id: number
      livello: 'Contatto' | 'Azienda'
      valore: string
      motivo: string
      note: string
      nome: string
    }) =>
      (
        await api.put(`/admin/esclusioni-business/${dati.id}`, {
          livello: dati.livello,
          valore: dati.valore,
          motivo: dati.motivo,
          note: dati.note,
          nome: dati.nome,
        })
      ).data,
    onSuccess: () => {
      toast.success(t('suppressionList.editedToast'))
      setInModifica(null)
      invalida()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const tutte = voci.data ?? []
  const perVista =
    vista === 'collegate' ? tutte.filter((v) => Boolean(v.collegato)) : tutte
  const cerca = ricerca.trim().toLowerCase()
  const righe = perVista.filter((v) =>
    corrispondeRicerca(cerca, [
      v.valore,
      v.note,
      v.collegato,
      v.nome,
      etichettaMotivo(v.motivo, t),
      etichettaOrigine(v.origine, t),
    ])
  )
  const pag = usePaginazione(righe)

  return (
    <section className='min-w-0 overflow-hidden rounded-lg border border-border bg-card'>
      <div className={FASCIA_PANNELLO}>
        <div className='min-w-0'>
          <h2 className='font-semibold'>{t('suppressionList.entries')}</h2>
          <p className='text-xs text-muted-foreground'>
            {t('list.results', { count: formatNumero(righe.length) })}
          </p>
        </div>
        <div className='ms-auto flex flex-wrap items-center gap-2'>
          <CampoRicerca
            value={ricerca}
            onChange={(v) => {
              setRicerca(v)
              pag.setPagina(1)
            }}
            t={t}
          />
          <Button
            variant='outline'
            size='sm'
            disabled={esporta.isPending}
            onClick={() => esporta.mutate(tutte)}
          >
            <Download />
            {t('suppressionList.exportExcel')}
          </Button>
          <Select
            value={vista}
            onValueChange={(v) => {
              setVista(v as VistaEsclusione)
              pag.setPagina(1)
            }}
          >
            <SelectTrigger size='sm' className='w-64'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value='collegate'>
                {t('suppressionList.viewLinked')}
              </SelectItem>
              <SelectItem value='tutte'>
                {t('suppressionList.viewAllEntries')}
              </SelectItem>
            </SelectContent>
          </Select>
          <Select
            value={stato}
            onValueChange={(v) => setStato(v as StatoBusiness)}
          >
            <SelectTrigger size='sm' className='w-40'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value='attive'>
                {t('suppressionList.active')}
              </SelectItem>
              <SelectItem value='rimosse'>
                {t('suppressionList.removed')}
              </SelectItem>
              <SelectItem value='tutte'>{t('suppressionList.all')}</SelectItem>
            </SelectContent>
          </Select>
        </div>
      </div>
      <div className='overflow-auto'>
        <Table>
          <TableHeader className='sticky top-0 z-20 bg-table-header shadow-[0_1px_0_var(--border)]'>
            <TableRow>
              <TableHead>{t('suppressionList.columnLevel')}</TableHead>
              <TableHead>{t('suppressionList.columnKey')}</TableHead>
              <TableHead>{t('suppressionList.columnReason')}</TableHead>
              <TableHead>{t('suppressionList.columnSource')}</TableHead>
              <TableHead className='whitespace-nowrap'>
                {t('suppressionList.columnCreatedAt')}
              </TableHead>
              <TableHead className='whitespace-nowrap'>
                {t('suppressionList.columnUpdatedAt')}
              </TableHead>
              <TableHead>{t('suppressionList.columnStatus')}</TableHead>
              <TableHead className='w-px whitespace-nowrap'>
                {t('suppressionList.columnRemoval')}
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {pag.visibili.map((v) => (
              <TableRow key={v.id}>
                <TableCell>
                  {v.livello === 'Contatto'
                    ? t('suppressionList.contact')
                    : t('suppressionList.company')}
                </TableCell>
                <TableCell>
                  {(v.collegato || v.nome || v.contattoId || v.aziendaId) && (
                    <div className='font-medium'>
                      <LinkRecord voce={v}>
                        {v.collegato ??
                          v.nome ??
                          t('suppressionList.hiddenRecord')}
                      </LinkRecord>
                    </div>
                  )}
                  <div
                    className={
                      v.collegato || v.nome || v.contattoId || v.aziendaId
                        ? 'font-mono text-xs text-muted-foreground'
                        : 'font-mono text-xs'
                    }
                  >
                    <LinkRecord voce={v}>
                      {v.valore ?? t('suppressionList.keyAdminOnly')}
                    </LinkRecord>
                  </div>
                </TableCell>
                <TableCell>
                  {etichettaMotivo(v.motivo, t)}
                  {v.note && (
                    <div className='text-xs text-muted-foreground'>
                      {v.note}
                    </div>
                  )}
                </TableCell>
                <TableCell className='text-xs'>
                  {etichettaOrigine(v.origine, t)}
                </TableCell>
                <TableCell className='whitespace-nowrap text-xs'>
                  {formatDataOra(v.createdAt)}
                </TableCell>
                <TableCell className='whitespace-nowrap text-xs'>
                  {formatDataOra(v.updatedAt)}
                </TableCell>
                <TableCell className='text-xs'>
                  {v.rimossaIl
                    ? t('suppressionList.removedOn', {
                        date: formatDataOra(v.rimossaIl),
                      })
                    : t('suppressionList.activeSince', {
                        date: formatDataOra(v.createdAt),
                      })}
                </TableCell>
                <TableCell>
                  {v.rimossaIl ? (
                    <span className='text-xs text-muted-foreground'>
                      {v.motivoRimozione} · {v.rimossaDa}
                    </span>
                  ) : (
                    <div className='flex items-center gap-1'>
                      {me?.isAdmin && (
                        <Button
                          size='sm'
                          variant='ghost'
                          aria-label={`${t('suppressionList.edit')} ${v.valore ?? v.id}`}
                          onClick={() => setInModifica(v)}
                        >
                          <Pencil />
                        </Button>
                      )}
                      <Button
                        size='sm'
                        variant='outline'
                        onClick={() => setInRimozione(v)}
                      >
                        {t('suppressionList.remove')}
                      </Button>
                    </div>
                  )}
                </TableCell>
              </TableRow>
            ))}
            {righe.length === 0 && (
              <TableRow>
                <TableCell
                  colSpan={6}
                  className='py-10 text-center text-sm text-muted-foreground'
                >
                  {t('suppressionList.empty')}
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </div>
      <PaginazioneLista pag={pag} t={t} />
      {inModifica && (
        <DialogModificaVoce
          voce={inModifica}
          pending={modifica.isPending}
          t={t}
          onClose={() => setInModifica(null)}
          onSave={(dati) => modifica.mutate({ id: inModifica.id, ...dati })}
        />
      )}
      {inRimozione && (
        <DialogRimuoviVoce
          voce={inRimozione}
          pending={rimuovi.isPending}
          t={t}
          onClose={() => setInRimozione(null)}
          onConfirm={(motivo) => rimuovi.mutate({ id: inRimozione.id, motivo })}
        />
      )}
    </section>
  )
}

/** Aggiunta di una voce business, aperta dalla CTA della pagina. */
function DialogAggiungiVoce({
  t,
  onClose,
}: {
  t: Traduci
  onClose: () => void
}) {
  const qc = useQueryClient()
  const [livello, setLivello] = useState<'Contatto' | 'Azienda'>('Contatto')
  const [valore, setValore] = useState('')
  const [motivo, setMotivo] = useState<(typeof MOTIVI)[number]>('Cliente')
  const [note, setNote] = useState('')
  const [nome, setNome] = useState('')
  const aggiungi = useMutation({
    mutationFn: async () =>
      (
        await api.post('/black-list', {
          livello,
          valore,
          motivo,
          note: note.trim() || null,
          nome: nome.trim() || null,
        })
      ).data,
    onSuccess: () => {
      toast.success(t('suppressionList.addedToast'))
      qc.invalidateQueries({ queryKey: ['black-list'] })
      onClose()
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t('suppressionList.addEntry')}</DialogTitle>
          <DialogDescription>
            {t('suppressionList.businessDescription')}
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-3'>
          <div className='grid gap-1.5'>
            <Label>{t('suppressionList.level')}</Label>
            <Select
              value={livello}
              onValueChange={(v) => setLivello(v as 'Contatto' | 'Azienda')}
            >
              <SelectTrigger>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='Contatto'>
                  {t('suppressionList.contact')}
                </SelectItem>
                <SelectItem value='Azienda'>
                  {t('suppressionList.company')}
                </SelectItem>
              </SelectContent>
            </Select>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='bl-valore'>
              {livello === 'Contatto'
                ? t('suppressionList.email')
                : t('suppressionList.vatNumber')}
            </Label>
            <Input
              id='bl-valore'
              value={valore}
              onChange={(e) => setValore(e.target.value)}
            />
          </div>
          <div className='grid gap-1.5'>
            <Label>{t('suppressionList.reason')}</Label>
            <Select
              value={motivo}
              onValueChange={(v) => setMotivo(v as (typeof MOTIVI)[number])}
            >
              <SelectTrigger>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {MOTIVI.map((m) => (
                  <SelectItem key={m} value={m}>
                    {etichettaMotivo(m, t)}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='bl-nome'>{t('suppressionList.name')}</Label>
            <Input
              id='bl-nome'
              value={nome}
              placeholder={t('suppressionList.namePlaceholder')}
              onChange={(e) => setNome(e.target.value)}
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='bl-note'>{t('suppressionList.note')}</Label>
            <Input
              id='bl-note'
              value={note}
              placeholder={t('suppressionList.notePlaceholder')}
              onChange={(e) => setNote(e.target.value)}
            />
          </div>
        </div>
        <DialogFooter>
          <Button variant='outline' onClick={onClose}>
            {t('common.cancel')}
          </Button>
          <Button
            onClick={() => aggiungi.mutate()}
            disabled={!valore.trim() || aggiungi.isPending}
          >
            {aggiungi.isPending
              ? t('suppressionList.saving')
              : t('suppressionList.add')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Import CSV delle esclusioni business (solo Admin), aperto dalla CTA della pagina. */
function DialogImportaCsv({ t, onClose }: { t: Traduci; onClose: () => void }) {
  const qc = useQueryClient()
  const [csv, setCsv] = useState('')
  const [esitoImport, setEsitoImport] = useState<{
    aggiunte: number
    errori: string[]
  } | null>(null)
  const importa = useMutation({
    mutationFn: async () =>
      (
        await api.post<{ aggiunte: number; errori: string[] }>(
          '/admin/esclusioni-business/import',
          { csv }
        )
      ).data,
    onSuccess: (esito) => {
      setEsitoImport(esito)
      if (esito.errori.length === 0) setCsv('')
      qc.invalidateQueries({ queryKey: ['black-list'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className='sm:max-w-2xl'>
        <DialogHeader>
          <DialogTitle>{t('suppressionList.importCsv')}</DialogTitle>
          <DialogDescription>
            {t('suppressionList.csvDescription')}
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-3'>
          <Textarea
            aria-label={t('suppressionList.csvAria')}
            rows={8}
            value={csv}
            onChange={(e) => setCsv(e.target.value)}
            placeholder={t('suppressionList.csvPlaceholder')}
          />
          <div>
            <Button
              type='button'
              variant='outline'
              size='sm'
              onClick={scaricaEsempioCsv}
            >
              <Download />
              {t('suppressionList.downloadCsvExample')}
            </Button>
          </div>
          {esitoImport && (
            <p className='text-sm text-muted-foreground'>
              {t('suppressionList.addedCount', {
                count: esitoImport.aggiunte,
              })}
              {esitoImport.errori.length > 0 &&
                ` · ${t('suppressionList.errors', { errors: esitoImport.errori.join('; ') })}`}
            </p>
          )}
        </div>
        <DialogFooter>
          <Button variant='outline' onClick={onClose}>
            {t('common.close')}
          </Button>
          <Button
            onClick={() => importa.mutate()}
            disabled={!csv.trim() || importa.isPending}
          >
            {importa.isPending
              ? t('suppressionList.saving')
              : t('suppressionList.import')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Import CSV delle email da escludere dai futuri arricchimenti (solo Admin). */
function DialogImportaEmailEscluse({
  t,
  onClose,
}: {
  t: Traduci
  onClose: () => void
}) {
  const qc = useQueryClient()
  const [csv, setCsv] = useState('')
  const [esitoImport, setEsitoImport] = useState<{
    corrispondenze: number
    nonTrovate: number
    emailNonTrovate: string[]
    errori: string[]
  } | null>(null)
  const importa = useMutation({
    mutationFn: async () =>
      (
        await api.post<{
          corrispondenze: number
          nonTrovate: number
          emailNonTrovate: string[]
          errori: string[]
        }>('/admin/esclusioni-email/import', { csv })
      ).data,
    onSuccess: (esito) => {
      setEsitoImport(esito)
      if (esito.errori.length === 0) setCsv('')
      qc.invalidateQueries({ queryKey: ['black-list'] })
      qc.invalidateQueries({ queryKey: ['contatto'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className='sm:max-w-2xl'>
        <DialogHeader>
          <DialogTitle>{t('suppressionList.importEmailCsv')}</DialogTitle>
          <DialogDescription>
            {t('suppressionList.emailCsvDescription')}
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-3'>
          <Textarea
            aria-label={t('suppressionList.emailCsvAria')}
            rows={8}
            value={csv}
            onChange={(e) => setCsv(e.target.value)}
            placeholder={t('suppressionList.emailCsvPlaceholder')}
          />
          <div>
            <Button
              type='button'
              variant='outline'
              size='sm'
              onClick={() =>
                scaricaCsvTesto('email\ninfo@esempio.it\n', 'email-escluse.csv')
              }
            >
              <Download />
              {t('suppressionList.downloadEmailCsvExample')}
            </Button>
          </div>
          {esitoImport && (
            <div className='space-y-1 text-sm text-muted-foreground'>
              <p>
                {t('suppressionList.emailImportSummary', {
                  matched: esitoImport.corrispondenze,
                  notFound: esitoImport.nonTrovate,
                })}
              </p>
              {esitoImport.emailNonTrovate.length > 0 && (
                <p>
                  {t('suppressionList.emailNotFoundList', {
                    emails: esitoImport.emailNonTrovate.join(', '),
                  })}
                </p>
              )}
              {esitoImport.errori.length > 0 && (
                <p>
                  {t('suppressionList.errors', {
                    errors: esitoImport.errori.join('; '),
                  })}
                </p>
              )}
            </div>
          )}
        </div>
        <DialogFooter>
          <Button variant='outline' onClick={onClose}>
            {t('common.close')}
          </Button>
          <Button
            onClick={() => importa.mutate()}
            disabled={!csv.trim() || importa.isPending}
          >
            {importa.isPending
              ? t('suppressionList.saving')
              : t('suppressionList.import')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/**
 * Modifica di una voce business (solo Admin). La chiave si può correggere: l'API ricalcola l'hash e risolve
 * di nuovo i collegamenti ai record, mentre provenienza e data di creazione restano della voce originale.
 */
function DialogModificaVoce({
  voce,
  pending,
  t,
  onSave,
  onClose,
}: {
  voce: Voce
  pending: boolean
  t: Traduci
  onSave: (dati: {
    livello: 'Contatto' | 'Azienda'
    valore: string
    motivo: string
    note: string
    nome: string
  }) => void
  onClose: () => void
}) {
  const [livello, setLivello] = useState<'Contatto' | 'Azienda'>(voce.livello)
  const [valore, setValore] = useState(voce.valore ?? '')
  const [motivo, setMotivo] = useState<string>(voce.motivo)
  const [note, setNote] = useState(voce.note ?? '')
  const [nome, setNome] = useState(voce.nome ?? '')
  const chiaveCambiata =
    livello !== voce.livello || valore !== (voce.valore ?? '')
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t('suppressionList.editEntry')}</DialogTitle>
          <DialogDescription>
            {t('suppressionList.editDescription')}
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-3'>
          <div className='grid gap-1.5'>
            <Label>{t('suppressionList.level')}</Label>
            <Select
              value={livello}
              onValueChange={(v) => setLivello(v as 'Contatto' | 'Azienda')}
            >
              <SelectTrigger>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='Contatto'>
                  {t('suppressionList.contact')}
                </SelectItem>
                <SelectItem value='Azienda'>
                  {t('suppressionList.company')}
                </SelectItem>
              </SelectContent>
            </Select>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='bl-mod-valore'>
              {livello === 'Contatto'
                ? t('suppressionList.email')
                : t('suppressionList.vatNumber')}
            </Label>
            <Input
              id='bl-mod-valore'
              value={valore}
              onChange={(e) => setValore(e.target.value)}
            />
          </div>
          <div className='grid gap-1.5'>
            <Label>{t('suppressionList.reason')}</Label>
            <Select value={motivo} onValueChange={setMotivo}>
              <SelectTrigger>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {MOTIVI.map((m) => (
                  <SelectItem key={m} value={m}>
                    {etichettaMotivo(m, t)}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='bl-mod-nome'>{t('suppressionList.name')}</Label>
            <Input
              id='bl-mod-nome'
              value={nome}
              placeholder={t('suppressionList.namePlaceholder')}
              onChange={(e) => setNome(e.target.value)}
            />
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='bl-mod-note'>{t('suppressionList.note')}</Label>
            <Textarea
              id='bl-mod-note'
              value={note}
              placeholder={t('suppressionList.notePlaceholder')}
              onChange={(e) => setNote(e.target.value)}
            />
          </div>
          {chiaveCambiata && (
            <p className='text-xs text-muted-foreground'>
              {t('suppressionList.keyChangeHint')}
            </p>
          )}
        </div>
        <DialogFooter>
          <Button variant='outline' onClick={onClose}>
            {t('common.cancel')}
          </Button>
          <Button
            disabled={pending || !valore.trim()}
            onClick={() => onSave({ livello, valore, motivo, note, nome })}
          >
            {pending ? t('suppressionList.saving') : t('common.save')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Rimozione di una voce business: il motivo è obbligatorio e si inserisce qui, non nella riga. */
function DialogRimuoviVoce({
  voce,
  pending,
  t,
  onConfirm,
  onClose,
}: {
  voce: Voce
  pending: boolean
  t: Traduci
  onConfirm: (motivo: string) => void
  onClose: () => void
}) {
  const [motivo, setMotivo] = useState('')
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t('suppressionList.removeEntry')}</DialogTitle>
          <DialogDescription>
            {t('suppressionList.removeDescription')}
          </DialogDescription>
        </DialogHeader>
        <div className='grid gap-3'>
          <div className='font-mono text-xs'>
            {voce.valore ?? t('suppressionList.keyAdminOnly')}
          </div>
          <div className='grid gap-1.5'>
            <Label htmlFor='bl-rimozione-motivo'>
              {t('suppressionList.removalReasonLabel')}
            </Label>
            <Input
              id='bl-rimozione-motivo'
              value={motivo}
              placeholder={t('suppressionList.removalReason')}
              onChange={(e) => setMotivo(e.target.value)}
            />
          </div>
        </div>
        <DialogFooter>
          <Button variant='outline' onClick={onClose}>
            {t('common.cancel')}
          </Button>
          <Button
            disabled={pending || !motivo.trim()}
            onClick={() => onConfirm(motivo.trim())}
          >
            {pending
              ? t('suppressionList.saving')
              : t('suppressionList.remove')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function ConsensiPanel({ t }: { t: Traduci }) {
  const [stato, setStato] = useState<StatoConsenso>('tutti')
  const [ricerca, setRicerca] = useState('')
  const consensi = useQuery({
    queryKey: ['admin', 'consensi', stato],
    queryFn: async () => {
      const getByState = async (value?: StatoConsenso) =>
        (
          await api.get<Consenso[]>('/admin/consensi', {
            params: { stato: value === 'tutti' ? undefined : value },
          })
        ).data
      if (stato !== 'tutti') {
        const righe = await getByState(stato)
        return righe.map((c) =>
          stato === 'pending' || stato === 'negato'
            ? { ...c, statoRegistrato: stato }
            : c
        )
      }
      const [tutte, pending, negate] = await Promise.all([
        getByState('tutti'),
        getByState('pending'),
        getByState('negato'),
      ])
      const pendingIds = new Set(pending.map((c) => c.id))
      const negateIds = new Set(negate.map((c) => c.id))
      return tutte.map((c) => ({
        ...c,
        statoRegistrato: pendingIds.has(c.id)
          ? ('pending' as const)
          : negateIds.has(c.id)
            ? ('negato' as const)
            : undefined,
      }))
    },
  })
  const cerca = ricerca.trim().toLowerCase()
  const righe = (consensi.data ?? []).filter((c) =>
    corrispondeRicerca(cerca, [
      c.emailNormalizzata,
      c.soggetto,
      c.finalita,
      c.fonte,
      c.modulo,
    ])
  )
  const pag = usePaginazione(righe)
  return (
    <section className='min-w-0 overflow-hidden rounded-lg border border-border bg-card'>
      <div className={FASCIA_PANNELLO}>
        <div className='min-w-0'>
          <h2 className='font-semibold'>{t('consentRegistry.entries')}</h2>
          <p className='text-xs text-muted-foreground'>
            {t('consentRegistry.description')}
          </p>
        </div>
        <div className='ms-auto flex flex-wrap items-center gap-2'>
          <CampoRicerca
            value={ricerca}
            onChange={(v) => {
              setRicerca(v)
              pag.setPagina(1)
            }}
            t={t}
          />
          <Select
            value={stato}
            onValueChange={(v) => setStato(v as StatoConsenso)}
          >
            <SelectTrigger size='sm' className='w-44'>
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value='tutti'>
                {t('consentRegistry.filter.all')}
              </SelectItem>
              <SelectItem value='attivo'>
                {t('consentRegistry.filter.active')}
              </SelectItem>
              <SelectItem value='revocato'>
                {t('consentRegistry.filter.revoked')}
              </SelectItem>
              <SelectItem value='pending'>
                {t('consentRegistry.filter.pending')}
              </SelectItem>
              <SelectItem value='negato'>
                {t('consentRegistry.filter.denied')}
              </SelectItem>
            </SelectContent>
          </Select>
        </div>
      </div>
      <div className='overflow-auto'>
        <Table>
          <TableHeader className='sticky top-0 z-20 bg-table-header shadow-[0_1px_0_var(--border)]'>
            <TableRow>
              <TableHead>{t('consentRegistry.subject')}</TableHead>
              <TableHead>{t('consentRegistry.purpose')}</TableHead>
              <TableHead>{t('consentRegistry.status')}</TableHead>
              <TableHead>{t('consentRegistry.source')}</TableHead>
              <TableHead>{t('consentRegistry.projection')}</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {pag.visibili.map((c) => (
              <TableRow key={c.id}>
                <TableCell>
                  <div className='font-mono text-xs'>
                    {c.emailNormalizzata ?? c.soggetto}
                  </div>
                  <div className='text-xs text-muted-foreground'>
                    {formatDataOra(c.registratoIl)}
                  </div>
                </TableCell>
                <TableCell>
                  <div className='font-medium'>{c.finalita}</div>
                  <div className='text-xs text-muted-foreground'>
                    {t('consentRegistry.informationVersion', {
                      version: c.informativa,
                    })}
                  </div>
                </TableCell>
                <TableCell>
                  <div>{statoConsenso(c, t)}</div>
                  {c.revocatoIl && (
                    <div className='text-xs text-muted-foreground'>
                      {formatDataOra(c.revocatoIl)}
                    </div>
                  )}
                </TableCell>
                <TableCell className='text-xs'>
                  {c.fonte}
                  {c.modulo ? ` · ${c.modulo}` : ''}
                </TableCell>
                <TableCell className='text-xs'>
                  {c.proiezioni.length === 0
                    ? t('consentRegistry.noProjection')
                    : c.proiezioni.map((p, i) => (
                        <div key={i}>
                          {statoProiezione(p, t)} ·{' '}
                          {t('consentRegistry.expiresOn', {
                            date: formatDataOra(p.scadeIl),
                          })}
                        </div>
                      ))}
                </TableCell>
              </TableRow>
            ))}
            {righe.length === 0 && (
              <TableRow>
                <TableCell
                  colSpan={6}
                  className='py-10 text-center text-sm text-muted-foreground'
                >
                  {t('consentRegistry.empty')}
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </div>
      <PaginazioneLista pag={pag} t={t} />
    </section>
  )
}

function GdprPanel({ t }: { t: Traduci }) {
  const [ricerca, setRicerca] = useState('')
  const proiezioni = useQuery({
    queryKey: ['admin', 'esclusioni-gdpr'],
    queryFn: async () =>
      (await api.get<Proiezione[]>('/admin/esclusioni-gdpr')).data,
  })
  const cerca = ricerca.trim().toLowerCase()
  const righe = (proiezioni.data ?? []).filter((p) =>
    corrispondeRicerca(cerca, [p.valoreHash, p.origine])
  )
  const pag = usePaginazione(righe)
  return (
    <section className='min-w-0 overflow-hidden rounded-lg border border-border bg-card'>
      <div className={FASCIA_PANNELLO}>
        <div className='min-w-0'>
          <h2 className='font-semibold'>{t('gdprExclusions.entries')}</h2>
          <p className='text-xs text-muted-foreground'>
            {t('gdprExclusions.description')}
          </p>
        </div>
        <div className='ms-auto flex flex-wrap items-center gap-2'>
          <CampoRicerca
            value={ricerca}
            onChange={(v) => {
              setRicerca(v)
              pag.setPagina(1)
            }}
            t={t}
          />
        </div>
      </div>
      <div className='overflow-auto'>
        <Table>
          <TableHeader className='sticky top-0 z-20 bg-table-header shadow-[0_1px_0_var(--border)]'>
            <TableRow>
              <TableHead>{t('gdprExclusions.level')}</TableHead>
              <TableHead>{t('gdprExclusions.hash')}</TableHead>
              <TableHead>{t('gdprExclusions.source')}</TableHead>
              <TableHead>{t('gdprExclusions.generated')}</TableHead>
              <TableHead>{t('gdprExclusions.expiry')}</TableHead>
              <TableHead>{t('gdprExclusions.status')}</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {pag.visibili.map((p, i) => (
              <TableRow key={p.id ?? `${p.valoreHash}-${i}`}>
                <TableCell>
                  {p.livello === 'Contatto'
                    ? t('suppressionList.contact')
                    : t('suppressionList.company')}
                </TableCell>
                <TableCell className='font-mono text-xs'>
                  {p.valoreHash
                    ? `gdpr:${p.valoreHash.slice(0, 12)}…`
                    : t('gdprExclusions.hashUnavailable')}
                </TableCell>
                <TableCell className='text-xs'>
                  {p.origine ?? '—'}
                  {p.consensoId
                    ? ` · ${t('gdprExclusions.consentId', { id: p.consensoId })}`
                    : ''}
                </TableCell>
                <TableCell className='text-xs'>
                  {formatDataOra(p.generataIl)}
                </TableCell>
                <TableCell className='text-xs'>
                  {formatDataOra(p.scadeIl)}
                </TableCell>
                <TableCell className='text-xs'>
                  {statoProiezione(p, t)}
                </TableCell>
              </TableRow>
            ))}
            {righe.length === 0 && (
              <TableRow>
                <TableCell
                  colSpan={6}
                  className='py-10 text-center text-sm text-muted-foreground'
                >
                  {t('gdprExclusions.empty')}
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </div>
      <PaginazioneLista pag={pag} t={t} />
    </section>
  )
}

function EmailEsclusePanel({ t }: { t: Traduci }) {
  const [ricerca, setRicerca] = useState('')
  const [pagina, setPagina] = useState(1)
  const [dimensione, setDimensione] = useState(25)
  const emailEscluse = useQuery({
    queryKey: ['admin', 'esclusioni-email', ricerca.trim(), pagina, dimensione],
    queryFn: async () =>
      (
        await api.get<EmailEsclusePagina>('/admin/esclusioni-email', {
          params: {
            q: ricerca.trim() || undefined,
            page: pagina,
            pageSize: dimensione,
          },
        })
      ).data,
    placeholderData: keepPreviousData,
  })
  const queryClient = useQueryClient()
  const elimina = useMutation({
    mutationFn: async (id: number) => {
      await api.delete(`/admin/esclusioni-email/${id}`)
    },
    onSuccess: () => {
      toast.success(t('emailExclusions.deleted'))
      void queryClient.invalidateQueries({
        queryKey: ['admin', 'esclusioni-email'],
      })
    },
    onError: (errore) => toast.error(errorMessage(errore)),
  })
  const righe = emailEscluse.data?.righe ?? []
  const totale = emailEscluse.data?.totale ?? 0
  const pag = {
    pagina,
    ultima: Math.max(1, Math.ceil(totale / dimensione)),
    dimensione,
    totale,
    setPagina,
    setDimensione: (d: number) => {
      setDimensione(d)
      setPagina(1)
    },
  }
  return (
    <section className='min-w-0 overflow-hidden rounded-lg border border-border bg-card'>
      <div className={FASCIA_PANNELLO}>
        <div className='min-w-0'>
          <h2 className='font-semibold'>{t('emailExclusions.entries')}</h2>
          <p className='text-xs text-muted-foreground'>
            {t('emailExclusions.description')}
          </p>
        </div>
        <div className='ms-auto flex flex-wrap items-center gap-2'>
          <CampoRicerca
            value={ricerca}
            onChange={(v) => {
              setRicerca(v)
              setPagina(1)
            }}
            t={t}
            placeholder={t('emailExclusions.searchPlaceholder')}
          />
        </div>
      </div>
      <div className='overflow-auto'>
        <Table>
          <TableHeader className='sticky top-0 z-20 bg-table-header shadow-[0_1px_0_var(--border)]'>
            <TableRow>
              <TableHead>{t('emailExclusions.email')}</TableHead>
              <TableHead>{t('emailExclusions.contact')}</TableHead>
              <TableHead>{t('emailExclusions.company')}</TableHead>
              <TableHead>{t('emailExclusions.excludedAt')}</TableHead>
              <TableHead>{t('emailExclusions.decidedBy')}</TableHead>
              <TableHead className='w-12' />
            </TableRow>
          </TableHeader>
          <TableBody>
            {emailEscluse.isPending && (
              <TableRow>
                <TableCell
                  colSpan={6}
                  className='py-10 text-center text-sm text-muted-foreground'
                >
                  {t('common.loading')}
                </TableCell>
              </TableRow>
            )}
            {!emailEscluse.isPending &&
              !emailEscluse.isError &&
              righe.map((riga) => {
                const contatto = [riga.contattoNome, riga.contattoCognome]
                  .filter(Boolean)
                  .join(' ')
                return (
                  <TableRow key={riga.id}>
                    <TableCell className='font-mono text-xs'>
                      {riga.email}
                    </TableCell>
                    <TableCell>
                      {riga.contattoId ? (
                        <Link
                          to='/contacts/$id'
                          params={{ id: String(riga.contattoId) }}
                          className='underline-offset-4 hover:underline'
                        >
                          {contatto || `#${riga.contattoId}`}
                        </Link>
                      ) : (
                        contatto || '—'
                      )}
                    </TableCell>
                    <TableCell>
                      {riga.aziendaId ? (
                        <Link
                          to='/companies/$id'
                          params={{ id: String(riga.aziendaId) }}
                          className='underline-offset-4 hover:underline'
                        >
                          {riga.azienda || `#${riga.aziendaId}`}
                        </Link>
                      ) : (
                        riga.azienda || '—'
                      )}
                    </TableCell>
                    <TableCell className='text-xs'>
                      {formatDataOra(riga.decisaIl ?? riga.creataIl)}
                    </TableCell>
                    <TableCell className='text-xs'>
                      {riga.decisaDa ?? '—'}
                    </TableCell>
                    <TableCell>
                      <Button
                        variant='ghost'
                        size='icon'
                        className='size-8 text-destructive hover:text-destructive'
                        disabled={
                          elimina.isPending && elimina.variables === riga.id
                        }
                        aria-label={t('emailExclusions.delete')}
                        title={t('emailExclusions.delete')}
                        onClick={() => {
                          if (
                            window.confirm(
                              t('emailExclusions.deleteConfirm', {
                                email: riga.email,
                              })
                            )
                          ) {
                            elimina.mutate(riga.id)
                          }
                        }}
                      >
                        <Trash2 />
                      </Button>
                    </TableCell>
                  </TableRow>
                )
              })}
            {emailEscluse.isError && (
              <TableRow>
                <TableCell
                  colSpan={6}
                  className='py-10 text-center text-sm text-destructive'
                >
                  {errorMessage(emailEscluse.error)}
                </TableCell>
              </TableRow>
            )}
            {!emailEscluse.isPending &&
              !emailEscluse.isError &&
              righe.length === 0 && (
                <TableRow>
                  <TableCell
                    colSpan={6}
                    className='py-10 text-center text-sm text-muted-foreground'
                  >
                    {t('emailExclusions.empty')}
                  </TableCell>
                </TableRow>
              )}
          </TableBody>
        </Table>
      </div>
      <PaginazioneLista pag={pag} t={t} />
    </section>
  )
}

export function ListaEsclusionePage() {
  const { t } = useI18n()
  const me = useMe()
  const [pannello, setPannello] = useState<Pannello>('business')
  const [aggiungiAperto, setAggiungiAperto] = useState(false)
  const [importAperto, setImportAperto] = useState(false)
  const [importEmailAperto, setImportEmailAperto] = useState(false)
  const admin = !!me?.isAdmin
  return (
    <>
      <PageHeader />
      <Main className='grid content-start gap-7 [&>*]:min-w-0'>
        <PageTitle
          title={t('suppressionList.title')}
          desc={t('suppressionList.description')}
        >
          <Button onClick={() => setAggiungiAperto(true)}>
            <Plus />
            {t('suppressionList.addEntry')}
          </Button>
          {admin && (
            <Button variant='outline' onClick={() => setImportAperto(true)}>
              <Upload />
              {t('suppressionList.importCsv')}
            </Button>
          )}
          {admin && (
            <Button
              variant='outline'
              onClick={() => setImportEmailAperto(true)}
            >
              <Upload />
              {t('suppressionList.importEmailCsv')}
            </Button>
          )}
        </PageTitle>

        <Tabs
          value={admin ? pannello : 'business'}
          onValueChange={(v) => setPannello(v as Pannello)}
          className='grid min-w-0 grid-cols-[minmax(0,1fr)] gap-6'
        >
          {admin && (
            <TabsList
              aria-label={t('privacy.tabs')}
              className='h-auto max-w-full justify-start overflow-x-auto'
            >
              <TabsTrigger value='business' className='flex-none'>
                {t('privacy.tab.business')}
              </TabsTrigger>
              <TabsTrigger value='email' className='flex-none'>
                {t('privacy.tab.emailExclusions')}
              </TabsTrigger>
              <TabsTrigger value='consensi' className='flex-none'>
                {t('privacy.tab.consents')}
              </TabsTrigger>
              <TabsTrigger value='gdpr' className='flex-none'>
                {t('privacy.tab.gdpr')}
              </TabsTrigger>
            </TabsList>
          )}
          <TabsContent value='business'>
            <ListaBusiness me={me} t={t} />
          </TabsContent>
          {admin && (
            <>
              <TabsContent value='email'>
                <EmailEsclusePanel t={t} />
              </TabsContent>
              <TabsContent value='consensi'>
                <ConsensiPanel t={t} />
              </TabsContent>
              <TabsContent value='gdpr'>
                <GdprPanel t={t} />
              </TabsContent>
            </>
          )}
        </Tabs>
      </Main>
      {aggiungiAperto && (
        <DialogAggiungiVoce t={t} onClose={() => setAggiungiAperto(false)} />
      )}
      {importAperto && admin && (
        <DialogImportaCsv t={t} onClose={() => setImportAperto(false)} />
      )}
      {importEmailAperto && admin && (
        <DialogImportaEmailEscluse
          t={t}
          onClose={() => setImportEmailAperto(false)}
        />
      )}
    </>
  )
}

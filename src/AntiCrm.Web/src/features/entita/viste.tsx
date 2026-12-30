import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useI18n } from '@/i18n/provider'
import {
  Bookmark,
  BookmarkPlus,
  Check,
  ChevronDown,
  Pencil,
  Save,
  Share2,
  Trash2,
} from 'lucide-react'
import { toast } from 'sonner'
import {
  api,
  errorMessage,
  type Entita,
  type EntityQuery,
  type Vista,
} from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { ConfirmDialog } from '@/components/confirm-dialog'
import {
  VISTA_MODIFICATI_ID,
  VISTA_RECENTI_ID,
  VISTA_TUTTI_ID,
} from './query-state'

export type VistaMenuItem = Omit<Vista, 'entita'>

// eslint-disable-next-line react-refresh/only-export-components
export function useVisteOggetto(tipo: number) {
  return useQuery({
    queryKey: ['viste-oggetto', tipo],
    queryFn: async () =>
      (await api.get<VistaMenuItem[]>(`/oggetti/${tipo}/viste`)).data,
    enabled: tipo > 0,
  })
}

// eslint-disable-next-line react-refresh/only-export-components
export function useViste(entita: Entita) {
  return useQuery({
    queryKey: ['viste', entita],
    queryFn: async () =>
      (await api.get<Vista[]>('/viste', { params: { entita } })).data,
  })
}

/** Selettore delle viste salvate (US-23): apri, salva, salva come, rinomina/condividi, elimina. */
export function VisteMenu({
  entita,
  oggettoId,
  vistaId,
  query,
  modificata,
  onApri,
}: (
  { entita: Entita; oggettoId?: never } | { entita?: never; oggettoId: number }
) & {
  vistaId?: number
  query: EntityQuery
  modificata: boolean
  onApri: (v: VistaMenuItem | null) => void
}) {
  const qc = useQueryClient()
  const { t } = useI18n()
  const path =
    oggettoId === undefined ? '/viste' : `/oggetti/${oggettoId}/viste`
  const key =
    oggettoId === undefined ? ['viste', entita] : ['viste-oggetto', oggettoId]
  const { data: viste = [] } = useQuery({
    queryKey: [...key, path, oggettoId, entita],
    queryFn: async () =>
      (
        await api.get<VistaMenuItem[]>(path, {
          params: oggettoId === undefined ? { entita } : undefined,
        })
      ).data,
  })
  const corrente = viste.find((v) => v.id === vistaId)
  const sistemi = viste.filter((v) => v.sistema)
  const nomeVista = (v?: VistaMenuItem) =>
    v?.id === VISTA_MODIFICATI_ID
      ? t('views.modifiedRecords')
      : v?.id === VISTA_RECENTI_ID
        ? t('views.recentRecords')
        : (v?.nome ?? t('views.allRecords'))
  const [dialogo, setDialogo] = useState<'nuova' | 'modifica' | null>(null)
  const [daEliminare, setDaEliminare] = useState<VistaMenuItem | null>(null)
  const [menuAperto, setMenuAperto] = useState(false)
  const [nome, setNome] = useState('')
  const [condivisa, setCondivisa] = useState(false)

  const salva = useMutation({
    mutationFn: async (p: {
      id?: number
      nome: string
      condivisa: boolean
      definizione: EntityQuery
    }) => {
      const body = {
        ...(oggettoId === undefined ? { entita } : {}),
        nome: p.nome,
        condivisa: p.condivisa,
        definizione: { ...p.definizione, page: 1 },
      }
      return p.id
        ? (await api.put<VistaMenuItem>(`${path}/${p.id}`, body)).data
        : (await api.post<VistaMenuItem>(path, body)).data
    },
    onSuccess: (v) => {
      qc.invalidateQueries({ queryKey: key })
      toast.success(t('views.saved', { name: v.nome }))
      setDialogo(null)
      onApri(v)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const rimuovi = useMutation({
    mutationFn: async (id: number) => api.delete(`${path}/${id}`),
    onSuccess: (_r, id) => {
      qc.invalidateQueries({ queryKey: key })
      toast.success(t('views.deleted'))
      if (vistaId === id) onApri(null)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const mie = viste.filter((v) => v.mia && !v.sistema)
  const condivise = viste.filter((v) => !v.mia && !v.sistema)

  return (
    <>
      <div className='flex items-center gap-1'>
        <DropdownMenu open={menuAperto} onOpenChange={setMenuAperto}>
          <DropdownMenuTrigger asChild>
            <Button
              variant='outline'
              size='sm'
              className='h-8 max-w-[24rem]'
              aria-label={`${t('views.savedViews')}: ${nomeVista(corrente)}`}
            >
              <Bookmark />
              <span className='truncate'>{nomeVista(corrente)}</span>
              {modificata && corrente && (
                <span
                  className='text-muted-foreground'
                  aria-label={t('views.modified')}
                >
                  •
                </span>
              )}
              <ChevronDown />
            </Button>
          </DropdownMenuTrigger>
          <DropdownMenuContent align='start' className='w-[27rem]'>
            <DropdownMenuItem onClick={() => onApri(null)}>
              <Check
                className={vistaId === VISTA_TUTTI_ID ? '' : 'opacity-0'}
              />
              {t('views.allRecords')}
            </DropdownMenuItem>
            {sistemi.map((v) => (
              <DropdownMenuItem key={v.id} onClick={() => onApri(v)}>
                <Check className={v.id === vistaId ? '' : 'opacity-0'} />
                <span className='truncate'>{nomeVista(v)}</span>
              </DropdownMenuItem>
            ))}
            {mie.length > 0 && (
              <DropdownMenuGroup>
                <DropdownMenuLabel>{t('views.myViews')}</DropdownMenuLabel>
                {mie.map((v) => (
                  <div key={v.id} className='flex items-center'>
                    <DropdownMenuItem
                      className='min-w-0 flex-1'
                      onClick={() => onApri(v)}
                    >
                      <Check className={v.id === vistaId ? '' : 'opacity-0'} />
                      <span className='truncate'>{v.nome}</span>
                      {v.condivisa && (
                        <Share2
                          className='ms-auto size-3.5 text-muted-foreground'
                          aria-label='condivisa'
                        />
                      )}
                    </DropdownMenuItem>
                    <DropdownMenuItem
                      aria-label={`${t('views.delete')} ${v.nome}`}
                      className='shrink-0 text-muted-foreground'
                      onSelect={() => {
                        setMenuAperto(false)
                        setDaEliminare(v)
                      }}
                    >
                      <Trash2 className='size-3.5' />
                      <span className='sr-only'>
                        {t('views.delete')} {v.nome}
                      </span>
                    </DropdownMenuItem>
                  </div>
                ))}
              </DropdownMenuGroup>
            )}
            {condivise.length > 0 && (
              <DropdownMenuGroup>
                <DropdownMenuLabel>
                  {t('views.sharedByOthers')}
                </DropdownMenuLabel>
                {condivise.map((v) => (
                  <DropdownMenuItem key={v.id} onClick={() => onApri(v)}>
                    <Check className={v.id === vistaId ? '' : 'opacity-0'} />
                    <span className='truncate'>{v.nome}</span>
                  </DropdownMenuItem>
                ))}
              </DropdownMenuGroup>
            )}
            <DropdownMenuSeparator />
            <DropdownMenuItem
              onClick={() => {
                setNome('')
                setCondivisa(false)
                setDialogo('nuova')
              }}
            >
              <BookmarkPlus />
              {t('views.saveAs')}
            </DropdownMenuItem>
            {corrente?.mia && (
              <>
                <DropdownMenuItem
                  onClick={() => {
                    setNome(corrente.nome)
                    setCondivisa(corrente.condivisa)
                    setDialogo('modifica')
                  }}
                >
                  <Pencil />
                  {t('views.renameOrShare')}
                </DropdownMenuItem>
                <DropdownMenuItem
                  variant='destructive'
                  onClick={() => corrente && setDaEliminare(corrente)}
                >
                  <Trash2 />
                  {t('views.deleteView')}
                </DropdownMenuItem>
              </>
            )}
          </DropdownMenuContent>
        </DropdownMenu>
        {corrente?.mia && modificata && (
          <Button
            size='sm'
            className='h-8'
            onClick={() =>
              salva.mutate({
                id: corrente.id,
                nome: corrente.nome,
                condivisa: corrente.condivisa,
                definizione: query,
              })
            }
            disabled={salva.isPending}
          >
            <Save />
            {t('views.saveView')}
          </Button>
        )}
      </div>

      <Dialog
        open={dialogo !== null}
        onOpenChange={(o) => !o && setDialogo(null)}
      >
        <DialogContent className='sm:max-w-md'>
          <form
            onSubmit={(e) => {
              e.preventDefault()
              if (!nome.trim()) return
              salva.mutate({
                id: dialogo === 'modifica' ? corrente?.id : undefined,
                nome: nome.trim(),
                condivisa,
                definizione:
                  dialogo === 'modifica' && corrente
                    ? modificata
                      ? query
                      : corrente.definizione
                    : query,
              })
            }}
            className='grid gap-4'
          >
            <DialogHeader>
              <DialogTitle>
                {dialogo === 'nuova'
                  ? t('views.saveView')
                  : t('views.editView')}
              </DialogTitle>
              <DialogDescription>{t('views.description')}</DialogDescription>
            </DialogHeader>
            <div className='grid gap-1.5'>
              <Label htmlFor='vista-nome'>{t('common.name')}</Label>
              <Input
                id='vista-nome'
                value={nome}
                onChange={(e) => setNome(e.target.value)}
                autoFocus
                required
                maxLength={100}
              />
            </div>
            <label className='flex items-center gap-2 text-sm'>
              <Checkbox
                checked={condivisa}
                onCheckedChange={(c) => setCondivisa(c === true)}
              />
              {t('views.shareReadOnly')}
            </label>
            <DialogFooter>
              <Button
                type='button'
                variant='ghost'
                onClick={() => setDialogo(null)}
              >
                {t('common.cancel')}
              </Button>
              <Button type='submit' disabled={!nome.trim() || salva.isPending}>
                {t('common.save')}
              </Button>
            </DialogFooter>
          </form>
        </DialogContent>
      </Dialog>

      <ConfirmDialog
        open={daEliminare !== null}
        onOpenChange={(o) => !o && setDaEliminare(null)}
        title={t('views.deleteView')}
        desc={t('views.confirmDelete', { name: daEliminare?.nome ?? '' })}
        confirmText={t('common.delete')}
        destructive
        isLoading={rimuovi.isPending}
        handleConfirm={() => {
          if (daEliminare) rimuovi.mutate(daEliminare.id)
          setDaEliminare(null)
        }}
      />
    </>
  )
}

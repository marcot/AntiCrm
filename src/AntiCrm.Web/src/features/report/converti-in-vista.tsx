import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { LayoutList } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import type { Colonna } from '@/features/oggetti/api'
import { useI18n } from '@/i18n/provider'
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
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { fromQuery } from '@/features/entita/query-state'
import { useReportCatalog, type SavedReport } from './api'
import { reportConvertibile, reportInVista } from './in-vista'

type VistaCreata = { id: number; definizione: Parameters<typeof fromQuery>[0] }

/** Crea una Vista dell'oggetto principale del report e apre l'elenco con quella vista. */
export function ConvertiInVista({ report }: { report: SavedReport }) {
  const { t } = useI18n()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const catalog = useReportCatalog().data
  const [aperto, setAperto] = useState(false)
  const [nome, setNome] = useState(report.nome)
  const [condivisa, setCondivisa] = useState(report.condiviso)

  const def = report.definizione
  const radice = def.radice
  // Per un report di Contatti la vista accetta anche i campi dell'Azienda collegata (`azienda.*`): servono le chiavi valide.
  const catalogoContatto = useQuery({
    queryKey: ['catalogo-vista', 'Contatto'],
    queryFn: async () => (await api.get<Colonna[]>('/catalogo/Contatto')).data,
    enabled: radice.tipo === 'contatto',
  })
  const chiaviVista = catalogoContatto.data ? new Set(catalogoContatto.data.map((c) => c.key)) : undefined
  const { query, scartati } = reportInVista(def, chiaviVista)
  const totaleScartati = scartati.colonne + scartati.filtri.length + scartati.ordinamenti
  const oggetto =
    radice.tipo === 'oggetto' ? catalog?.oggetti.find((o) => o.id === radice.oggettoId) : undefined

  const converti = useMutation({
    mutationFn: async () => {
      const body = { nome: nome.trim(), condivisa, definizione: query }
      if (radice.tipo === 'oggetto')
        return (await api.post<VistaCreata>(`/oggetti/${radice.oggettoId}/viste`, body)).data
      return (
        await api.post<VistaCreata>('/viste', {
          ...body,
          entita: radice.tipo === 'azienda' ? 'Azienda' : 'Contatto',
        })
      ).data
    },
    onSuccess: async (vista) => {
      await qc.invalidateQueries({ queryKey: ['viste'] })
      await qc.invalidateQueries({ queryKey: ['viste-oggetto'] })
      toast.success(t('views.saved', { name: nome.trim() }))
      setAperto(false)
      const search = fromQuery(vista.definizione, vista.id)
      if (radice.tipo === 'azienda') void navigate({ to: '/companies', search })
      else if (radice.tipo === 'contatto') void navigate({ to: '/contacts', search })
      else if (oggetto) void navigate({ to: '/objects/$name', params: { name: oggetto.name }, search })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const convertibile = reportConvertibile(def)
  const apri = () => {
    setNome(report.nome)
    setCondivisa(report.condiviso)
    setAperto(true)
  }

  return (
    <>
      <Button
        variant='outline'
        onClick={apri}
        disabled={!convertibile || (radice.tipo === 'oggetto' && !oggetto)}
        title={convertibile ? undefined : t('report.convertNotAvailable')}
      >
        <LayoutList />
        {t('report.convertToView')}
      </Button>
      <Dialog open={aperto} onOpenChange={setAperto}>
        <DialogContent>
          <form
            className='grid gap-4'
            onSubmit={(e) => {
              e.preventDefault()
              if (nome.trim()) converti.mutate()
            }}
          >
            <DialogHeader>
              <DialogTitle>{t('report.convertToView')}</DialogTitle>
              <DialogDescription>{t('report.convertToViewDescription')}</DialogDescription>
            </DialogHeader>
            <div className='grid gap-1.5'>
              <Label htmlFor='report-vista-nome'>{t('common.name')}</Label>
              <Input
                id='report-vista-nome'
                value={nome}
                onChange={(e) => setNome(e.target.value)}
                autoFocus
                required
                maxLength={100}
              />
            </div>
            <label className='flex items-center gap-2 text-sm'>
              <Checkbox checked={condivisa} onCheckedChange={(c) => setCondivisa(c === true)} />
              {t('views.shareReadOnly')}
            </label>
            {totaleScartati > 0 && (
              <p className='rounded-md border border-border bg-muted/30 px-3 py-2 text-sm text-muted-foreground'>
                {t('report.convertDropped', {
                  colonne: scartati.colonne,
                  filtri: scartati.filtri.length,
                  ordinamenti: scartati.ordinamenti,
                })}
                {scartati.filtri.length > 0 && (
                  <span className='mt-2 block'>
                    {t('report.convertDroppedFilters')}{' '}
                    {scartati.filtri
                      .map(
                        (f) =>
                          `${f.campo} ${t(`report.opPhrase.${f.op}`)}${
                            f.op === 'isEmpty' || f.op === 'isNotEmpty' ? '' : ` «${f.valore}»`
                          }`
                      )
                      .join('; ')}
                  </span>
                )}
              </p>
            )}
            <DialogFooter>
              <Button type='button' variant='ghost' onClick={() => setAperto(false)}>
                {t('common.cancel')}
              </Button>
              <Button type='submit' disabled={!nome.trim() || converti.isPending}>
                {t('common.save')}
              </Button>
            </DialogFooter>
          </form>
        </DialogContent>
      </Dialog>
    </>
  )
}

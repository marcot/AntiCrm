import { useQuery } from '@tanstack/react-query'
import { api } from '@/lib/api'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { useI18n } from '@/i18n/provider'
import { type CampoOm, type OggettoOm } from './api'

type Uso = { tipo: string; nome: string; descrizione: string }

/** Ordine e chiave delle sezioni: ogni tipo di uso ha il suo titolo. */
const SEZIONI: [string, string][] = [
  ['Formula', 'objectManager.usoFormula'],
  ['Vista', 'objectManager.usoVista'],
  ['Report', 'objectManager.usoReport'],
  ['Dashboard', 'objectManager.usoDashboard'],
  ['Regola', 'objectManager.usoRegola'],
  ['Azione', 'objectManager.usoAzione'],
]

/** Dove è usato un campo: formule, viste, report, dashboard, regole di validazione e azioni. */
export function DialogoUsoCampo({
  oggetto,
  campo,
  onClose,
}: {
  oggetto: OggettoOm
  campo: CampoOm
  onClose: () => void
}) {
  const { t } = useI18n()
  const { data, isLoading } = useQuery({
    queryKey: ['om', 'uso', oggetto.name, campo.name],
    queryFn: async () =>
      (
        await api.get<{ usi: Uso[] }>(
          `/admin/object-manager/oggetti/${oggetto.name}/campi/${campo.name}/uso`
        )
      ).data.usi,
  })
  const usi = data ?? []

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className='sm:max-w-lg'>
        <DialogHeader>
          <DialogTitle>
            {t('objectManager.usoTitolo')}: {campo.etichetta}
          </DialogTitle>
          <DialogDescription>
            <span className='font-mono'>{campo.name}</span>
          </DialogDescription>
        </DialogHeader>
        {isLoading && <p className='text-sm'>{t('objectManager.caricamento')}</p>}
        {!isLoading && usi.length === 0 && (
          <p className='text-sm text-muted-foreground'>{t('objectManager.nessunUso')}</p>
        )}
        <div className='grid gap-4 text-sm'>
          {SEZIONI.map(([tipo, chiave]) => {
            const voci = usi.filter((u) => u.tipo === tipo)
            if (voci.length === 0) return null
            return (
              <div key={tipo} className='grid gap-1'>
                <p className='font-medium'>{t(chiave)}</p>
                <ul className='list-disc ps-5'>
                  {voci.map((u, n) => (
                    <li key={`${n}-${u.descrizione}`}>{u.descrizione}</li>
                  ))}
                </ul>
              </div>
            )
          })}
        </div>
      </DialogContent>
    </Dialog>
  )
}

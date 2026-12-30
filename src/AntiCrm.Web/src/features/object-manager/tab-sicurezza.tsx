import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { useI18n } from '@/i18n/provider'
import { api, errorMessage } from '@/lib/api'
import { Input } from '@/components/ui/input'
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
import {
  type LivelloCampo,
  type OggettoOm,
  type PermessoCampoOm,
  usePermessiCampoOm,
} from './api'

const livelli: LivelloCampo[] = ['Modifica', 'SolaLettura', 'Nascosto']

/**
 * Sicurezza a livello di campo (fase 7, punto 3): per ogni campo, il livello di Admin e di Utente. Ogni cambio si salva
 * subito. I campi di identificazione (Name, Ragione sociale, Nome e cognome) non compaiono: restano sempre visibili.
 */
export function TabSicurezza({ oggetto }: { oggetto: OggettoOm }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const { data: campi = [], isLoading } = usePermessiCampoOm(oggetto.name)
  const [cerca, setCerca] = useState('')

  const salva = useMutation({
    mutationFn: async (riga: {
      chiave: string
      ruolo: 'Admin' | 'User'
      livello: LivelloCampo
    }) =>
      api.put(
        `/admin/object-manager/oggetti/${oggetto.name}/permessi-campo`,
        [riga]
      ),
    onSuccess: () => {
      toast.success(t('objectManager.sicurezzaSalvata'))
      qc.invalidateQueries({ queryKey: ['om', 'permessi', oggetto.name] })
      qc.invalidateQueries({ queryKey: ['catalogo'] })
      qc.invalidateQueries({ queryKey: ['om', 'campi', oggetto.name] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const etichetta = (l: LivelloCampo) =>
    t(
      l === 'Modifica'
        ? 'objectManager.livelloModifica'
        : l === 'SolaLettura'
          ? 'objectManager.livelloSolaLettura'
          : 'objectManager.livelloNascosto'
    )

  const cercaNorm = cerca.trim().toLowerCase()
  const visibili = campi.filter(
    (c) =>
      !cercaNorm ||
      c.etichetta.toLowerCase().includes(cercaNorm) ||
      c.chiave.toLowerCase().includes(cercaNorm)
  )

  const cella = (c: PermessoCampoOm, ruolo: 'Admin' | 'User') => {
    const valore = ruolo === 'Admin' ? c.admin : c.user
    return (
      <Select
        value={valore}
        disabled={salva.isPending}
        onValueChange={(v) =>
          salva.mutate({ chiave: c.chiave, ruolo, livello: v as LivelloCampo })
        }
      >
        <SelectTrigger
          className='w-40'
          aria-label={`${t(ruolo === 'Admin' ? 'objectManager.ruoloAdmin' : 'objectManager.ruoloUser')} · ${c.etichetta}`}
        >
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          {livelli.map((l) => (
            <SelectItem key={l} value={l}>
              {etichetta(l)}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    )
  }

  return (
    <div className='grid gap-4'>
      <p className='text-sm text-muted-foreground'>
        {t('objectManager.sicurezzaDesc')}
      </p>
      <Input
        value={cerca}
        onChange={(e) => setCerca(e.target.value)}
        placeholder={t('objectManager.cercaCampo')}
        className='max-w-sm'
      />
      {!isLoading && visibili.length === 0 && (
        <p className='text-sm text-muted-foreground'>
          {t('objectManager.sicurezzaNessuno')}
        </p>
      )}
      {visibili.length > 0 && (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t('objectManager.sicurezzaCampo')}</TableHead>
              <TableHead>{t('objectManager.ruoloAdmin')}</TableHead>
              <TableHead>{t('objectManager.ruoloUser')}</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {visibili.map((c) => (
              <TableRow key={c.chiave}>
                <TableCell>
                  {c.etichetta}{' '}
                  <span className='font-mono text-xs text-muted-foreground'>
                    ({c.chiave})
                  </span>
                </TableCell>
                <TableCell>{cella(c, 'Admin')}</TableCell>
                <TableCell>{cella(c, 'User')}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </div>
  )
}

import { useRef, useState } from 'react'
import { Download, Upload } from 'lucide-react'
import { toast } from 'sonner'
import { useI18n } from '@/i18n/provider'
import { useMe } from '@/stores/auth-store'
import { api, errorMessage } from '@/lib/api'
import { scaricaBlob } from '@/features/entita/export'
import { Button } from '@/components/ui/button'
import { ActionTooltip } from '@/components/action-tooltip'

/** Nome del file dall'intestazione Content-Disposition, con un ripiego se manca. */
function nomeDaHeader(disposizione: unknown, ripiego: string) {
  const testo = String(disposizione ?? '')
  const m = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(testo)
  return decodeURIComponent(m?.[1] ?? m?.[2] ?? ripiego)
}

/**
 * Scarica la definizione come file JSON. Visibile solo agli Admin: il server impone comunque la stessa regola.
 * Con `soloIcona` mostra la sola icona, con il nome come etichetta accessibile e nel suggerimento.
 */
export function PulsanteEsporta({ url, soloIcona = false, nome }: { url: string; soloIcona?: boolean; nome?: string }) {
  const me = useMe()
  const { t } = useI18n()
  const [inCorso, setInCorso] = useState(false)
  if (!me?.isAdmin) return null

  const esporta = async () => {
    setInCorso(true)
    try {
      const r = await api.get(url, { responseType: 'blob' })
      scaricaBlob(r.data as Blob, nomeDaHeader(r.headers['content-disposition'], 'anticrm.json'))
    } catch (e) {
      toast.error(errorMessage(e))
    } finally {
      setInCorso(false)
    }
  }

  if (soloIcona) {
    const etichetta = nome ? `${t('portability.export')} ${nome}` : t('portability.export')
    return (
      <ActionTooltip label={etichetta}>
        <Button variant='ghost' size='icon' disabled={inCorso} aria-label={etichetta} onClick={() => void esporta()}>
          <Download />
        </Button>
      </ActionTooltip>
    )
  }
  return (
    <Button variant='outline' size='sm' disabled={inCorso} onClick={() => void esporta()}>
      <Download />
      {t('portability.export')}
    </Button>
  )
}

/**
 * Carica un file JSON esportato da un altro ambiente: crea sempre una copia, senza sovrascrivere.
 * Se mancano oggetti o relazioni nell'ambiente, il server li elenca e il messaggio li mostra.
 */
export function PulsanteImporta({ url, onImportato }: { url: string; onImportato: (id: number) => void }) {
  const me = useMe()
  const { t } = useI18n()
  const input = useRef<HTMLInputElement>(null)
  const [inCorso, setInCorso] = useState(false)
  if (!me?.isAdmin) return null

  const scelto = async (file: File | undefined) => {
    if (!file) return
    setInCorso(true)
    try {
      let busta: unknown
      try {
        busta = JSON.parse(await file.text())
      } catch {
        toast.error(t('portability.invalidFile'))
        return
      }
      const { data } = await api.post<{ id: number }>(url, busta)
      toast.success(t('portability.imported'))
      onImportato(data.id)
    } catch (e) {
      const riferimenti = (e as { response?: { data?: { errors?: { riferimenti?: string[] } } } })
        .response?.data?.errors?.riferimenti
      toast.error(errorMessage(e), riferimenti?.length ? { description: riferimenti.join(' · ') } : undefined)
    } finally {
      setInCorso(false)
      if (input.current) input.current.value = ''
    }
  }

  return (
    <>
      <input
        ref={input}
        type='file'
        accept='application/json,.json'
        className='hidden'
        aria-label={t('portability.import')}
        onChange={(ev) => void scelto(ev.target.files?.[0])}
      />
      <Button variant='outline' disabled={inCorso} onClick={() => input.current?.click()}>
        <Upload />
        {t('portability.import')}
      </Button>
    </>
  )
}

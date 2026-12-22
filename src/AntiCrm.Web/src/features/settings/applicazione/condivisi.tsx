import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Label } from '@/components/ui/label'
import { PasswordInput } from '@/components/password-input'

/** Valori delle impostazioni applicative, con l'origine di ciascuno (ambiente / impostato qui / assente). */
export type ImpostazioniApplicative = {
  llmProvider: string | null
  anthropicChiave: string | null
  anthropicModello: string | null
  openAiChiave: string | null
  openAiBaseUrl: string | null
  openAiModello: string | null
  searxngUrl: string | null
  resendChiave: string | null
  mittente: string | null
  origine: Record<string, string>
}

export const AUTOMATICO = '__auto__'

export function useImpostazioniApplicative() {
  return useQuery({
    queryKey: ['admin', 'impostazioni'],
    queryFn: async () => (await api.get<ImpostazioniApplicative>('/admin/impostazioni')).data,
  })
}

/** Salva solo i campi passati (gli altri restano come sono: null = lascia invariato, '' = torna all'ambiente). */
export function useSalvaImpostazioniApplicative() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (campi: Record<string, unknown>) => api.put('/admin/impostazioni', campi),
    onSuccess: () => {
      toast.success('Impostazioni salvate')
      qc.invalidateQueries({ queryKey: ['admin', 'impostazioni'] })
      qc.invalidateQueries({ queryKey: ['arricchimenti', 'tipi'] })
      qc.invalidateQueries({ queryKey: ['diagnostica'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
}

/** Una impostazione per riga: etichetta, controllo, aiuto e origine del valore in uso. */
export function Riga({
  id,
  etichetta,
  origine,
  aiuto,
  children,
}: {
  id: string
  etichetta: string
  origine?: string
  aiuto?: string
  children: React.ReactNode
}) {
  return (
    <div className='grid gap-1.5 border-b pb-4 last:border-b-0 last:pb-0'>
      <Label htmlFor={id}>{etichetta}</Label>
      {children}
      {aiuto && <p className='text-xs text-muted-foreground'>{aiuto}</p>}
      <OrigineDa origine={origine} />
    </div>
  )
}

export function OrigineDa({ origine }: { origine?: string }) {
  if (!origine) return null
  if (origine === 'illeggibile')
    return (
      <p className='text-xs text-destructive'>
        Valore salvato <strong>non più leggibile</strong> (chiavi di cifratura cambiate, per esempio dopo un ripristino): reinseriscilo.
      </p>
    )
  const testo =
    origine === 'ambiente' ? 'in uso dalle variabili d’ambiente (.env)' : origine === 'impostazione' ? 'impostato qui' : 'non impostato'
  return (
    <p className='text-xs text-muted-foreground'>
      Valore attuale: <strong>{testo}</strong>
    </p>
  )
}

export function Segreto({
  id,
  etichetta,
  valore,
  origine,
  aiuto,
  onChange,
}: {
  id: string
  etichetta: string
  valore: string
  origine?: string
  aiuto: string
  onChange: (v: string) => void
}) {
  return (
    <Riga id={id} etichetta={etichetta} origine={origine} aiuto={aiuto}>
      <PasswordInput id={id} value={valore} onChange={(e) => onChange(e.target.value)} autoComplete='off' placeholder='(invariata)' className='max-w-md' />
    </Riga>
  )
}

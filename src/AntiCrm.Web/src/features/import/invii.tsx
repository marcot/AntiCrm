import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'

type Anteprima = { intestazioni: string[]; colonnaSuggerita: string | null }
type Esito = {
  lette: number
  contattiTrovati: number
  nonTrovate: number
  emailNonTrovate: string[]
  aziendeAggiornate: number
  aziendeInvariate: number
  errori: string[]
}

/** Import degli invii: l'azienda passa da «Da valutare» o «Creata la bozza email» a «Contattato via email». */
export function ImportInvii() {
  const qc = useQueryClient()
  const [csv, setCsv] = useState('')
  const [nomeFile, setNomeFile] = useState('')
  const [anteprima, setAnteprima] = useState<Anteprima | null>(null)
  const [colonna, setColonna] = useState('')
  const [esito, setEsito] = useState<Esito | null>(null)

  const leggi = useMutation({
    mutationFn: async (file: File) => {
      const testo = await file.text()
      const { data } = await api.post<Anteprima>('/import/invii/anteprima', {
        csv: testo,
      })
      return { testo, nome: file.name, data }
    },
    onSuccess: ({ testo, nome, data }) => {
      setCsv(testo)
      setNomeFile(nome)
      setAnteprima(data)
      setColonna(data.colonnaSuggerita ?? '')
      setEsito(null)
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const importa = useMutation({
    mutationFn: async () =>
      (await api.post<Esito>('/import/invii', { csv, colonna })).data,
    onSuccess: (e) => {
      setEsito(e)
      qc.invalidateQueries({ queryKey: ['aziende'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const scegli = anteprima && !anteprima.colonnaSuggerita
  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Invii email</h2>
        </CardTitle>
        <p className='text-sm text-muted-foreground'>
          Carica il CSV delle email inviate: per ogni destinatario
          l&apos;azienda del contatto passa a «Contattato via email».
        </p>
        <ul className='list-disc pl-5 text-sm text-muted-foreground'>
          <li>
            Il cambio avviene solo se l&apos;azienda è in «Da valutare» o in
            «Creata la bozza email».
          </li>
          <li>Con qualsiasi altra qualifica l&apos;azienda resta invariata.</li>
        </ul>
      </CardHeader>
      <CardContent className='grid gap-3'>
        <Input
          type='file'
          accept='.csv,.txt'
          aria-label='File CSV degli invii'
          onChange={(e) => {
            const f = e.target.files?.[0]
            if (f) leggi.mutate(f)
          }}
        />
        {anteprima && (
          <div className='grid gap-2 text-sm'>
            <p className='text-muted-foreground'>
              {nomeFile}:{' '}
              {scegli
                ? 'scegli la colonna con le email.'
                : 'una sola colonna, uso quella.'}
            </p>
            {scegli && (
              <Select value={colonna} onValueChange={setColonna}>
                <SelectTrigger
                  className='w-72'
                  aria-label='Colonna con le email'
                >
                  <SelectValue placeholder='Scegli la colonna' />
                </SelectTrigger>
                <SelectContent>
                  {anteprima.intestazioni.map((h) => (
                    <SelectItem key={h} value={h}>
                      {h}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            )}
            <div>
              <Button
                onClick={() => importa.mutate()}
                disabled={!colonna || importa.isPending}
              >
                {importa.isPending ? 'Importo…' : 'Importa invii'}
              </Button>
            </div>
          </div>
        )}
        {esito && (
          <div className='space-y-1 text-sm text-muted-foreground'>
            <p>
              {esito.lette} email lette · {esito.contattiTrovati} contatti
              trovati · {esito.aziendeAggiornate} aziende passate a «Contattato
              via email» · {esito.aziendeInvariate} lasciate invariate ·{' '}
              {esito.nonTrovate} email non trovate.
            </p>
            {esito.emailNonTrovate.length > 0 && (
              <p>Non trovate: {esito.emailNonTrovate.join(', ')}</p>
            )}
            {esito.errori.length > 0 && (
              <p>Errori: {esito.errori.join('; ')}</p>
            )}
          </div>
        )}
      </CardContent>
    </Card>
  )
}

import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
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
  aziendeRiportate: number
  jobId: number | null
  errori: string[]
}

/** Import degli errori di invio: esclude l'email, riporta l'azienda a «Da valutare» e accoda «Indovina email». */
export function ImportErroriInvio() {
  const qc = useQueryClient()
  const [csv, setCsv] = useState('')
  const [nomeFile, setNomeFile] = useState('')
  const [anteprima, setAnteprima] = useState<Anteprima | null>(null)
  const [colonna, setColonna] = useState('')
  const [esito, setEsito] = useState<Esito | null>(null)

  const leggi = useMutation({
    mutationFn: async (file: File) => {
      const testo = await file.text()
      const { data } = await api.post<Anteprima>(
        '/import/errori-invio/anteprima',
        { csv: testo }
      )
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
      (await api.post<Esito>('/import/errori-invio', { csv, colonna })).data,
    onSuccess: (e) => {
      setEsito(e)
      qc.invalidateQueries({ queryKey: ['contatto'] })
      qc.invalidateQueries({ queryKey: ['jobs'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })

  const manca = anteprima && !anteprima.colonnaSuggerita
  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Errori di invio email</h2>
        </CardTitle>
        <p className='text-sm text-muted-foreground'>
          Carica il CSV dei rimbalzi: per ogni destinatario l&apos;email viene
          esclusa dai futuri arricchimenti, l&apos;azienda torna a «Da valutare»
          e parte «Indovina email» sul contatto.
        </p>
      </CardHeader>
      <CardContent className='grid gap-3'>
        <Input
          type='file'
          accept='.csv,.txt'
          aria-label='File CSV degli errori di invio'
          onChange={(e) => {
            const f = e.target.files?.[0]
            if (f) leggi.mutate(f)
          }}
        />
        {anteprima && (
          <div className='grid gap-2 text-sm'>
            <p className='text-muted-foreground'>
              {nomeFile}:{' '}
              {manca
                ? 'la colonna «destinatario_originale» non c’è, scegli quella con le email.'
                : 'colonna «destinatario_originale» trovata.'}
            </p>
            {manca && (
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
                {importa.isPending ? 'Importo…' : 'Importa errori di invio'}
              </Button>
            </div>
          </div>
        )}
        {esito && (
          <div className='space-y-1 text-sm text-muted-foreground'>
            <p>
              {esito.lette} email lette · {esito.contattiTrovati} contatti
              esclusi · {esito.aziendeRiportate} aziende riportate a «Da
              valutare» · {esito.nonTrovate} non trovate.
            </p>
            {esito.jobId && (
              <p>
                «Indovina email» accodato:{' '}
                <Link to='/jobs' className='text-primary hover:underline'>
                  vedi i job
                </Link>
                .
              </p>
            )}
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

import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Save, Search, CheckCircle2, XCircle, Loader2 } from 'lucide-react'
import { toast } from 'sonner'
import { api, errorMessage } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Separator } from '@/components/ui/separator'
import {
  Riga,
  useImpostazioniApplicative,
  useSalvaImpostazioniApplicative,
} from '../applicazione/condivisi'
import { ContentSection } from '../components/content-section'

type EsitoRicerca = {
  ok: boolean
  messaggio: string
  millisecondi: number
  query: string
  motore: string
  risultati: { title: string; url: string }[]
}
type DiagnosticaRicerca = { searxng: string | null; motori: string[] }

export function SettingsRicerca() {
  return (
    <ContentSection
      title='Ricerca web'
      desc='Il motore usato da «Trova e verifica sito aziendale», «Trova pagina LinkedIn» e «Profilo aziendale (AI)».'
    >
      <Ricerca />
    </ContentSection>
  )
}

/** Una impostazione per riga; la prova di ricerca è in Impostazioni › Diagnostica. */
function Ricerca() {
  const { data } = useImpostazioniApplicative()
  const salva = useSalvaImpostazioniApplicative()
  const [modifiche, setModifiche] = useState<Record<string, string>>({})
  const { data: diag } = useQuery({
    queryKey: ['diagnostica'],
    queryFn: async () =>
      (await api.get<{ ricerca: DiagnosticaRicerca }>('/diagnostica')).data,
  })
  const ricerca = diag?.ricerca
  const [queryTest, setQueryTest] = useState(
    'site:linkedin.com/company paprika-software'
  )
  const [esitoProva, setEsitoProva] = useState<EsitoRicerca | null>(null)

  const provaRicerca = useMutation({
    mutationFn: async () =>
      (
        await api.post<EsitoRicerca>('/diagnostica/ricerca', {
          query: queryTest,
        })
      ).data,
    onSuccess: (r) => setEsitoProva(r),
    onError: (e) => toast.error(errorMessage(e)),
  })
  const campo = (chiave: string, dalServer: string | null | undefined) =>
    modifiche[chiave] ?? dalServer ?? ''
  const imposta = (chiave: string, valore: string) =>
    setModifiche((m) => ({ ...m, [chiave]: valore }))
  const o = data?.origine ?? {}

  return (
    <div className='grid gap-4'>
      <Riga
        id='searxng'
        etichetta='Indirizzo dell’istanza SearXNG'
        origine={o['ricerca.searxng']}
        aiuto='Senza un’istanza SearXNG si usano DuckDuckGo e Bing, che spesso non bastano (non rispettano gli operatori come site:). Il valore va senza /search finale.'
      >
        <Input
          id='searxng'
          className='max-w-md'
          value={campo('searxngUrl', data?.searxngUrl)}
          onChange={(e) => imposta('searxngUrl', e.target.value)}
          placeholder='https://searx.example.org'
        />
      </Riga>

      <div className='flex flex-wrap gap-2'>
        <Button
          onClick={() =>
            salva.mutate({ searxngUrl: campo('searxngUrl', data?.searxngUrl) })
          }
          disabled={salva.isPending}
        >
          <Save />
          Salva
        </Button>
      </div>

      <Separator className='my-6' />

      <div>
        <h4 className='text-sm font-medium'>Diagnostica</h4>
        <p className='mb-3 text-xs text-muted-foreground'>
          Motori in uso e verifica della ricerca web.
        </p>
        <div className='grid gap-1 text-sm'>
          <div className='flex flex-wrap gap-2'>
            <span className='text-muted-foreground'>Motori:</span>
            <span>{(ricerca?.motori ?? []).join(' → ') || '—'}</span>
          </div>
          <div className='flex flex-wrap gap-2'>
            <span className='text-muted-foreground'>SearXNG:</span>
            <span>
              {ricerca?.searxng ? (
                <code className='text-xs'>{ricerca.searxng}</code>
              ) : (
                <span className='text-muted-foreground'>
                  non configurata (DuckDuckGo + Bing)
                </span>
              )}
            </span>
          </div>
        </div>
        <div className='mt-3 grid max-w-xl gap-1.5'>
          <label className='text-xs text-muted-foreground'>
            Query di prova
          </label>
          <Input
            value={queryTest}
            onChange={(e) => setQueryTest(e.target.value)}
            placeholder='site:linkedin.com/company paprika-software'
          />
        </div>
        <div className='mt-3 flex flex-wrap items-center gap-3'>
          <Button
            onClick={() => provaRicerca.mutate()}
            disabled={provaRicerca.isPending || queryTest.trim().length === 0}
          >
            {provaRicerca.isPending ? (
              <Loader2 className='animate-spin' />
            ) : (
              <Search />
            )}
            Prova la ricerca web
          </Button>
          {esitoProva && (
            <p
              className={
                esitoProva.ok
                  ? 'text-sm text-green-700 dark:text-green-500'
                  : 'text-sm text-destructive'
              }
            >
              {esitoProva.ok ? (
                <CheckCircle2 className='mr-1 inline size-4' />
              ) : (
                <XCircle className='mr-1 inline size-4' />
              )}
              {esitoProva.motore}: {esitoProva.messaggio}
              {esitoProva.millisecondi > 0 && (
                <span className='text-muted-foreground'>
                  {' '}
                  ({esitoProva.millisecondi} ms)
                </span>
              )}
              {esitoProva.ok && esitoProva.risultati.length > 0 && (
                <span className='text-muted-foreground'>
                  {' '}
                  · {esitoProva.risultati.length} risultati
                </span>
              )}
            </p>
          )}
          {esitoProva?.ok && esitoProva.risultati.length > 0 && (
            <ul className='mt-3 grid gap-0.5 text-xs'>
              {esitoProva.risultati.map((r) => (
                <li key={r.url}>
                  <span className='break-all'>{r.url}</span>{' '}
                  <span className='text-muted-foreground'>{r.title}</span>
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>
    </div>
  )
}

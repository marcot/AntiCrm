import { useState, type ReactNode } from 'react'
import { Link } from '@tanstack/react-router'
import { AlertTriangle, ExternalLink, SearchX } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import type { EntitaOdoo, RisultatoOdoo } from './api'
import { ConfrontoOdooDialog } from './confronto-dialog'

/** Lo stato di una delle query Odoo: il blocco non sa né da dove arriva né come si cerca. */
export type QueryOdoo = {
  data: RisultatoOdoo | undefined
  isPending: boolean
  isFetching: boolean
  refetch: () => void
}

/**
 * Sezione «Odoo» in una card propria, nella scheda azienda e in quella contatto. Mostra il partner trovato, con un
 * link alla scheda in Odoo. Non compare quando l'integrazione non è configurata, l'amministratore l'ha nascosta dal
 * Setup, o manca il dato con cui si cerca (P.IVA per l'azienda, email per il contatto).
 */
export function SezioneOdoo({
  entita,
  id,
  query: { data, isPending, isFetching, refetch },
  chiave,
}: {
  entita: EntitaOdoo
  id: number
  query: QueryOdoo
  /** Come si chiama il dato di ricerca nei messaggi: «Partita IVA» o «email». */
  chiave: string
}) {
  const [confronto, setConfronto] = useState(false)

  if (isPending)
    return (
      <Sezione>
        <div className='grid gap-2' aria-busy='true'>
          <Skeleton className='h-4 w-48' />
          <Skeleton className='h-4 w-72' />
        </div>
      </Sezione>
    )

  // Un errore del nostro endpoint non deve rompere la scheda: la sezione semplicemente non compare.
  if (!data) return null

  // Scrittura: si propone solo se il server dice che l'utente può scrivere da questa scheda.
  const azione =
    data.scrivibile && (data.stato === 'ok' || data.stato === 'nonTrovato') ? (
      <>
        <Button variant='outline' size='sm' onClick={() => setConfronto(true)}>
          {data.stato === 'ok' ? 'Aggiorna in Odoo' : 'Crea in Odoo'}
        </Button>
        {confronto && (
          <ConfrontoOdooDialog
            entita={entita}
            id={id}
            aperto={confronto}
            onOpenChange={setConfronto}
          />
        )}
      </>
    ) : null

  switch (data.stato) {
    case 'nonConfigurato':
    case 'disattivato':
    case 'senzaPiva':
    case 'senzaEmail':
      return null

    case 'senzaChiave':
      return (
        <Sezione>
          <p className='text-sm text-muted-foreground'>
            Per vedere il partner in Odoo imposta la tua chiave API nelle{' '}
            <Link to='/impostazioni-utente/odoo' className='underline'>
              impostazioni Odoo
            </Link>
            .
          </p>
        </Sezione>
      )

    case 'nonTrovato':
      return (
        <Sezione>
          <div className='flex flex-wrap items-center gap-3 text-sm'>
            <p className='flex items-center gap-2 text-muted-foreground'>
              <SearchX className='size-4' aria-hidden />
              Non trovata in Odoo con questa {chiave}.
            </p>
            {azione}
          </div>
        </Sezione>
      )

    case 'nonAutorizzato':
    case 'nonRaggiungibile':
      return (
        <Sezione>
          <div className='flex flex-wrap items-center gap-3 text-sm'>
            <p className='flex items-center gap-2 text-destructive'>
              <AlertTriangle className='size-4' aria-hidden />
              {data.stato === 'nonAutorizzato'
                ? 'Odoo ha rifiutato la tua chiave o i tuoi diritti.'
                : 'Odoo non risponde in questo momento.'}
            </p>
            <Button
              variant='outline'
              size='sm'
              onClick={() => refetch()}
              disabled={isFetching}
            >
              Riprova
            </Button>
          </div>
        </Sezione>
      )

    case 'ok':
      return (
        <Sezione>
          <dl className='grid gap-x-6 gap-y-3 sm:grid-cols-2'>
            {data.righe?.map((r) => (
              <div key={r.etichetta}>
                <dt className='text-sm text-muted-foreground'>{r.etichetta}</dt>
                <dd className='break-words'>{r.valore ?? '—'}</dd>
              </div>
            ))}
          </dl>
          <div className='mt-3 flex flex-wrap items-center gap-3 text-sm'>
            {data.link && (
              <a
                href={data.link}
                target='_blank'
                rel='noopener noreferrer'
                className='inline-flex items-center gap-1 underline'
              >
                Apri in Odoo
                <ExternalLink className='size-3.5' aria-hidden />
              </a>
            )}
            {data.altri > 0 && (
              <span className='text-muted-foreground'>
                Altre {data.altri} schede in Odoo hanno la stessa {chiave}.
              </span>
            )}
            {azione}
          </div>
        </Sezione>
      )
  }
}

function Sezione({ children }: { children: ReactNode }) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Odoo</h2>
        </CardTitle>
      </CardHeader>
      <CardContent>{children}</CardContent>
    </Card>
  )
}

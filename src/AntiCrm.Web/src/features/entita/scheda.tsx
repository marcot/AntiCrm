import type { ReactNode } from 'react'
import { useI18n } from '@/i18n/provider'
import { formatNumero, formatData } from '@/lib/format'
import { cn } from '@/lib/utils'
import { AnteprimaHtml } from '@/features/email-templates/editor-html-visuale'
import { CopiaEmail } from '@/features/entita/copia-email'
import { sfondiCampo } from '@/features/entita/catalogo'
import { QualificaBadge } from '@/features/entita/qualifica-badge'

/**
 * Pannello di una scheda di dettaglio: fascia d'intestazione come nelle liste,
 * corpo compatto. Sostituisce la Card delle schede, così ogni pannello si legge allo stesso modo.
 */
export function PannelloScheda({
  titolo,
  azioni,
  className,
  children,
}: {
  titolo: ReactNode
  azioni?: ReactNode
  className?: string
  children: ReactNode
}) {
  return (
    <section
      className={cn(
        'min-w-0 overflow-hidden rounded-lg border border-border bg-card',
        className
      )}
    >
      <header className='flex min-h-11 items-center justify-between gap-3 border-b border-border bg-table-header px-4 py-2'>
        <h2 className='text-base leading-tight font-semibold'>{titolo}</h2>
        {azioni && (
          <div className='flex flex-wrap items-center gap-2'>{azioni}</div>
        )}
      </header>
      <div className='p-4'>{children}</div>
    </section>
  )
}

/** Griglia di coppie etichetta/valore di un pannello: stessa misura in tutte le schede. */
export function CampiScheda({
  colonne,
  children,
}: {
  colonne?: 1 | 2 | 3
  children: ReactNode
}) {
  return (
    <dl
      className={cn(
        'grid gap-x-6 gap-y-4',
        colonne === 1 && 'grid-cols-1',
        colonne === 2 && 'sm:grid-cols-2',
        (colonne === undefined || colonne === 3) &&
          'sm:grid-cols-2 xl:grid-cols-3'
      )}
    >
      {children}
    </dl>
  )
}

/** Una coppia etichetta/valore: l'etichetta sopra, il valore sotto, nessun vuoto laterale. */
export function CampoScheda({
  etichetta,
  mono,
  intero,
  vuoto,
  evidenza,
  children,
}: {
  etichetta: ReactNode
  /** Colore del campo (chiave di sfondiCampo): tinge etichetta e valore. */
  evidenza?: string | null
  mono?: boolean
  /** Occupa l'intera riga della griglia (testi lunghi). */
  intero?: boolean
  vuoto?: boolean
  children: ReactNode
}) {
  return (
    <div
      className={cn(
        'min-w-0',
        intero && 'sm:col-span-2 xl:col-span-3',
        evidenza &&
          cn('rounded-md border px-3 py-2', sfondiCampo[evidenza] ?? sfondiCampo.slate)
      )}
    >
      <dt className='text-xs leading-snug font-semibold text-muted-foreground'>
        {etichetta}
      </dt>
      <dd
        className={cn(
          'mt-0.5 text-sm leading-normal break-words whitespace-pre-wrap',
          mono && 'font-mono',
          vuoto && 'text-muted-foreground'
        )}
      >
        {children}
      </dd>
    </div>
  )
}

/** Sezioni di campi del record, con titolo di sezione e filetto di separazione. */
export function Riepilogo({
  sezioni,
  valori,
  htmlKeys,
  collapsedKeys,
}: {
  /** Chiavi dei campi il cui valore è HTML da mostrare in sola lettura (come nell'editor dei template). */
  htmlKeys?: string[]
  /** Chiavi dei campi testuali mostrati chiusi finché l'utente non li espande. */
  collapsedKeys?: string[]
  sezioni: {
    titolo: string
    colonne?: 1 | 2
    campi: {
      key: string
      label: string
      tipo: string
      evidenza?: string | null
    }[]
  }[]
  valori: Record<string, string>
}) {
  const { t } = useI18n()
  return (
    <div className='grid gap-5'>
      {sezioni.map((s, i) => (
        <section
          key={s.titolo}
          className={cn(i > 0 && 'border-t border-border pt-5')}
        >
          <h3 className='mb-3 text-sm font-semibold'>{s.titolo}</h3>
          <CampiScheda colonne={s.colonne === 1 ? 1 : undefined}>
            {s.campi.map((c) => {
              const v = valori[c.key]
              return (
                <CampoScheda
                  key={c.key}
                  etichetta={c.label}
                  evidenza={c.evidenza}
                  intero={c.tipo === 'TestoLungo'}
                  vuoto={!v}
                >
                  {v && htmlKeys?.includes(c.key) ? (
                    <AnteprimaHtml html={v} />
                  ) : v && collapsedKeys?.includes(c.key) ? (
                    <details className='group'>
                      <summary className='cursor-pointer text-primary hover:underline focus-visible:outline-2 focus-visible:outline-offset-2'>
                        <span className='group-open:hidden'>
                          {t('objects.showTextBody')}
                        </span>
                        <span className='hidden group-open:inline'>
                          {t('objects.hideTextBody')}
                        </span>
                      </summary>
                      <div className='mt-2'>{v}</div>
                    </details>
                  ) : v ? (
                    <>
                      {c.tipo === 'Email' ? (
                        <span className='inline-flex max-w-full items-center gap-1'>
                          <span className='min-w-0 break-all'>{v}</span>
                          <CopiaEmail email={v} />
                        </span>
                      ) : c.tipo === 'Url' ? (
                        <a
                          href={/^https?:/.test(v) ? v : `https://${v}`}
                          target='_blank'
                          rel='noreferrer noopener'
                          className='text-primary hover:underline'
                        >
                          {v}
                        </a>
                      ) : c.tipo === 'Numero' ? (
                        formatNumero(v)
                      ) : c.tipo === 'Booleano' ? (
                        v === 'true' ? (
                          t('common.yes')
                        ) : (
                          t('common.no')
                        )
                      ) : c.tipo === 'Data' ? (
                        formatData(v)
                      ) : c.key === 'qualifica' ? (
                        <QualificaBadge nome={v} />
                      ) : (
                        v
                      )}
                    </>
                  ) : (
                    '—'
                  )}
                </CampoScheda>
              )
            })}
          </CampiScheda>
        </section>
      ))}
    </div>
  )
}

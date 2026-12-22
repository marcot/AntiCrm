import { useEffect, useState, type ReactNode } from 'react'
import { Link } from '@tanstack/react-router'
import { useI18n } from '@/i18n/provider'
import {
  Ban,
  Boxes,
  Building2,
  Clock,
  FileText,
  Search,
  User,
  X,
} from 'lucide-react'
import { useMe } from '@/stores/auth-store'
import { formatNumero } from '@/lib/format'
import { rotteRecord } from '@/lib/record-routes'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import {
  cercaPagine,
  useRisultatiRicerca,
  useStoricoRicerche,
  type RisultatiRicerca,
  type VoceStorico,
} from './dati'

/** Righe mostrate per gruppo nella pagina; la lista completa si apre da «Vedi tutti». */
const RIGHE_PER_GRUPPO = 8

/** Il nome è l'unico link della riga: per aziende, contatti, record e pagine è il campo principale. */
const LINK_NOME =
  'block truncate text-sm font-medium text-foreground hover:text-primary hover:underline focus-visible:rounded-sm focus-visible:ring-[3px] focus-visible:ring-ring/50 focus-visible:outline-none'

const LINK_IN_TESTO =
  'font-medium text-foreground hover:text-primary hover:underline focus-visible:rounded-sm focus-visible:ring-[3px] focus-visible:ring-ring/50 focus-visible:outline-none'

const TESTO_RIGA = 'block truncate text-xs text-muted-foreground'

const LINK_VEDI_TUTTI =
  'shrink-0 text-sm font-medium text-primary hover:underline'

type Props = {
  /** Testo cercato, letto dall'URL (`/search?q=…`): il link di ritorno riapre gli stessi risultati. */
  q: string
  /** Aggiorna l'URL. `replace` evita una voce di cronologia per ogni lettera digitata. */
  onCerca: (q: string, replace?: boolean) => void
}

export function RicercaPage({ q, onCerca }: Props) {
  const me = useMe()
  const { t } = useI18n()
  const { voci, aggiungi, rimuovi, svuota } = useStoricoRicerche(me?.id)
  const [testo, setTesto] = useState(q)
  const cercato = q.trim()
  const risultati = useRisultatiRicerca(cercato, RIGHE_PER_GRUPPO)
  const pagine = cercaPagine(cercato, !!me?.isAdmin, t)

  // Il campo segue l'URL quando cambia da fuori (indietro/avanti, voce dello storico).
  const [qVisto, setQVisto] = useState(q)
  if (q !== qVisto) {
    setQVisto(q)
    setTesto(q)
  }

  // Mentre si digita l'URL si aggiorna dopo una pausa, senza creare voci di cronologia.
  useEffect(() => {
    const pulito = testo.trim()
    if (pulito === cercato) return
    const timer = setTimeout(() => onCerca(pulito, true), 300)
    return () => clearTimeout(timer)
  }, [testo, cercato, onCerca])

  // Una ricerca entra nello storico quando resta ferma: così le lettere intermedie non vi finiscono.
  useEffect(() => {
    if (cercato.length < 2) return
    const timer = setTimeout(() => aggiungi(cercato), 1200)
    return () => clearTimeout(timer)
  }, [cercato, aggiungi])

  const dati: RisultatiRicerca | undefined = risultati.data
  const haRisultati =
    !!dati &&
    (dati.aziende.righe.length > 0 ||
      dati.contatti.righe.length > 0 ||
      dati.oggetti.length > 0 ||
      dati.esclusioni.righe.length > 0 ||
      dati.emailEscluse.righe.length > 0)

  const storico = (
    <Storico
      voci={voci}
      onApri={(v) => onCerca(v)}
      onRimuovi={rimuovi}
      onSvuota={svuota}
    />
  )

  return (
    <>
      <PageHeader />
      <Main className='grid gap-7'>
        <PageTitle
          title={t('search.page.title')}
          desc={t('search.page.description')}
        />

        <div className='grid gap-2'>
          <form
            role='search'
            className='relative'
            onSubmit={(e) => {
              e.preventDefault()
              onCerca(testo.trim())
              aggiungi(testo)
            }}
          >
            <label htmlFor='ricerca-pagina' className='sr-only'>
              {t('search.page.inputLabel')}
            </label>
            <Search
              aria-hidden='true'
              className='pointer-events-none absolute inset-s-3.5 top-1/2 size-5 -translate-y-1/2 text-muted-foreground'
            />
            <Input
              id='ricerca-pagina'
              autoFocus
              autoComplete='off'
              value={testo}
              onChange={(e) => setTesto(e.target.value)}
              placeholder={t('search.page.placeholder')}
              className='h-12 ps-11 pe-11 text-base md:text-base'
            />
            {testo && (
              <Button
                type='button'
                variant='ghost'
                size='icon'
                className='absolute inset-e-1.5 top-1/2 -translate-y-1/2'
                aria-label={t('search.page.clearInput')}
                onClick={() => {
                  setTesto('')
                  onCerca('', true)
                }}
              >
                <X />
              </Button>
            )}
          </form>
          {testo.trim().length === 1 && (
            <p className='text-sm text-muted-foreground'>
              {t('search.page.minChars')}
            </p>
          )}
        </div>

        {cercato.length < 2 ? (
          <div className='max-w-3xl'>{storico}</div>
        ) : (
          <div className='grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_18rem]'>
            <div className='grid min-w-0 gap-5'>
              {risultati.isSuccess && !haRisultati && pagine.length === 0 && (
                <p className='text-sm text-muted-foreground'>
                  {t('search.page.noResults', { q: cercato })}
                </p>
              )}

              {dati && dati.aziende.righe.length > 0 && (
                <Gruppo
                  titolo={t('nav.companies')}
                  conteggio={t('search.page.found', {
                    n: formatNumero(dati.aziende.totale),
                  })}
                  vediTutti={
                    <Link
                      to='/companies'
                      search={{ q: cercato }}
                      className={LINK_VEDI_TUTTI}
                    >
                      {t('search.page.seeAll')}
                    </Link>
                  }
                >
                  {dati.aziende.righe.map((r) => {
                    const dettagli = [
                      r.partitaIva
                        ? `${t('search.page.vat')} ${r.partitaIva}`
                        : null,
                      r.citta,
                    ]
                      .filter(Boolean)
                      .join(' · ')
                    return (
                      <Riga
                        key={`a${r.id}`}
                        icona={<Building2 className='size-4' />}
                      >
                        <Link
                          to={rotteRecord.Azienda}
                          params={{ id: String(r.id) }}
                          className={LINK_NOME}
                        >
                          {String(r.ragioneSociale)}
                        </Link>
                        {dettagli && (
                          <span className={TESTO_RIGA}>{dettagli}</span>
                        )}
                        {r.contattoPrincipale && (
                          <span className={TESTO_RIGA}>
                            {t('search.page.mainContact')}:{' '}
                            {r.contattoPrincipaleId ? (
                              <Link
                                to={rotteRecord.Contatto}
                                params={{ id: String(r.contattoPrincipaleId) }}
                                className={LINK_IN_TESTO}
                              >
                                {r.contattoPrincipale}
                              </Link>
                            ) : (
                              r.contattoPrincipale
                            )}
                          </span>
                        )}
                      </Riga>
                    )
                  })}
                </Gruppo>
              )}

              {dati && dati.contatti.righe.length > 0 && (
                <Gruppo
                  titolo={t('nav.contacts')}
                  conteggio={t('search.page.found', {
                    n: formatNumero(dati.contatti.totale),
                  })}
                  vediTutti={
                    <Link
                      to='/contacts'
                      search={{ q: cercato }}
                      className={LINK_VEDI_TUTTI}
                    >
                      {t('search.page.seeAll')}
                    </Link>
                  }
                >
                  {dati.contatti.righe.map((r) => (
                    <Riga key={`c${r.id}`} icona={<User className='size-4' />}>
                      <Link
                        to={rotteRecord.Contatto}
                        params={{ id: String(r.id) }}
                        className={LINK_NOME}
                      >
                        {String(r.nomeCompleto)}
                      </Link>
                      {r['azienda.ragioneSociale'] && (
                        <span className={TESTO_RIGA}>
                          {r['azienda.id'] ? (
                            <Link
                              to={rotteRecord.Azienda}
                              params={{ id: String(r['azienda.id']) }}
                              className={LINK_IN_TESTO}
                            >
                              {String(r['azienda.ragioneSociale'])}
                            </Link>
                          ) : (
                            String(r['azienda.ragioneSociale'])
                          )}
                        </span>
                      )}
                    </Riga>
                  ))}
                </Gruppo>
              )}

              {dati && dati.esclusioni.righe.length > 0 && (
                <Gruppo
                  titolo={t('nav.suppressionList')}
                  conteggio={t('search.page.found', {
                    n: formatNumero(dati.esclusioni.totale),
                  })}
                  vediTutti={
                    <Link to='/black-list' className={LINK_VEDI_TUTTI}>
                      {t('search.page.seeAll')}
                    </Link>
                  }
                >
                  {dati.esclusioni.righe.map((r) => (
                    <Riga key={`e${r.id}`} icona={<Ban className='size-4' />}>
                      <span className={LINK_NOME}>
                        {r.collegato ?? r.nome ?? r.valore ?? r.motivo}
                      </span>
                      <span className={TESTO_RIGA}>
                        {[r.motivo, r.note].filter(Boolean).join(' · ')}
                      </span>
                    </Riga>
                  ))}
                </Gruppo>
              )}

              {dati && dati.emailEscluse.righe.length > 0 && (
                <Gruppo
                  titolo={t('privacy.tab.emailExclusions')}
                  conteggio={t('search.page.found', {
                    n: formatNumero(dati.emailEscluse.totale),
                  })}
                  vediTutti={
                    <Link to='/black-list' className={LINK_VEDI_TUTTI}>
                      {t('search.page.seeAll')}
                    </Link>
                  }
                >
                  {dati.emailEscluse.righe.map((r) => (
                    <Riga key={`m${r.id}`} icona={<Ban className='size-4' />}>
                      <span className={LINK_NOME}>{r.email}</span>
                      <span className={TESTO_RIGA}>
                        {[
                          [r.contattoNome, r.contattoCognome]
                            .filter(Boolean)
                            .join(' '),
                          r.azienda,
                        ]
                          .filter(Boolean)
                          .join(' · ')}
                      </span>
                    </Riga>
                  ))}
                </Gruppo>
              )}

              {dati?.oggetti.map((g) => (
                <Gruppo
                  key={`o${g.tipo}`}
                  titolo={g.plurale}
                  conteggio={t('search.page.found', {
                    n: formatNumero(g.righe.length),
                  })}
                  vediTutti={
                    <Link
                      to='/objects/$name'
                      params={{ name: g.name }}
                      search={{ q: cercato }}
                      className={LINK_VEDI_TUTTI}
                    >
                      {t('search.page.seeAll')}
                    </Link>
                  }
                >
                  {g.righe.map((r) => (
                    <Riga key={`o${r.id}`} icona={<Boxes className='size-4' />}>
                      <Link
                        to={rotteRecord.Oggetto}
                        params={{ name: g.name, id: String(r.id) }}
                        className={LINK_NOME}
                      >
                        {r.titolo}
                      </Link>
                    </Riga>
                  ))}
                </Gruppo>
              ))}

              {pagine.length > 0 && (
                <Gruppo titolo={t('search.page.pages')}>
                  {pagine.map((p) => (
                    <Riga key={p.url} icona={<FileText className='size-4' />}>
                      <Link to={p.url} className={LINK_NOME}>
                        {p.title}
                      </Link>
                    </Riga>
                  ))}
                </Gruppo>
              )}
            </div>

            {storico}
          </div>
        )}
      </Main>
    </>
  )
}

function Gruppo({
  titolo,
  conteggio,
  vediTutti,
  children,
}: {
  titolo: string
  conteggio?: string
  vediTutti?: ReactNode
  children: ReactNode
}) {
  return (
    <section className='overflow-hidden rounded-lg border bg-card'>
      <header className='flex items-center justify-between gap-3 border-b bg-table-header px-4 py-2.5'>
        <div className='min-w-0'>
          <h2 className='text-sm font-semibold'>{titolo}</h2>
          {conteggio && (
            <p className='text-xs text-muted-foreground'>{conteggio}</p>
          )}
        </div>
        {vediTutti}
      </header>
      <ul className='divide-y'>{children}</ul>
    </section>
  )
}

/** Riga di risultato: icona e, a fianco, il contenuto. I link stanno solo dove servono (nome, contatto principale). */
function Riga({ icona, children }: { icona: ReactNode; children: ReactNode }) {
  return (
    <li className='flex items-start gap-3 px-4 py-3'>
      <span className='mt-0.5 grid size-9 shrink-0 place-items-center rounded-md bg-primary/10 text-primary'>
        {icona}
      </span>
      <div className='grid min-w-0 flex-1 gap-0.5'>{children}</div>
    </li>
  )
}

function Storico({
  voci,
  onApri,
  onRimuovi,
  onSvuota,
}: {
  voci: VoceStorico[]
  onApri: (q: string) => void
  onRimuovi: (q: string) => void
  onSvuota: () => void
}) {
  const { t } = useI18n()
  return (
    <section className='overflow-hidden rounded-lg border bg-card'>
      <header className='flex items-center justify-between gap-3 border-b bg-table-header px-4 py-2.5'>
        <h2 className='text-sm font-semibold'>{t('search.page.recent')}</h2>
        {voci.length > 0 && (
          <Button variant='ghost' size='sm' onClick={onSvuota}>
            {t('search.page.clearRecent')}
          </Button>
        )}
      </header>
      {voci.length === 0 ? (
        <p className='px-4 py-6 text-sm text-muted-foreground'>
          {t('search.page.recentEmpty')}
        </p>
      ) : (
        <ul className='divide-y'>
          {voci.map((v) => (
            <li
              key={v.q}
              className='flex items-center transition-colors hover:bg-accent'
            >
              <button
                type='button'
                onClick={() => onApri(v.q)}
                className='flex min-w-0 flex-1 items-center gap-3 px-4 py-2.5 text-start'
              >
                <Clock
                  aria-hidden='true'
                  className='size-4 shrink-0 text-muted-foreground'
                />
                <span className='truncate text-sm'>{v.q}</span>
              </button>
              <Button
                variant='ghost'
                size='icon'
                className='me-1 shrink-0'
                aria-label={t('search.page.removeRecent', { q: v.q })}
                onClick={() => onRimuovi(v.q)}
              >
                <X />
              </Button>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

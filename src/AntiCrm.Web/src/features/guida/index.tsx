import { useI18n } from '@/i18n/provider'
import { Main } from '@/components/layout/main'
import { PageHeader, PageTitle } from '@/components/layout/page-header'
import guidaIt from '../../../../../docs/user-guide.it.md?raw'
import guidaEn from '../../../../../docs/user-guide.md?raw'
import { Markdown, slug } from './markdown'

/** The guide lives in docs/user-guide.md (English) and docs/user-guide.it.md (Italian): this page publishes the section matching the user's language, without duplicating the text. */
function sezione(markdown: string, titolo: string) {
  const inizio = markdown.indexOf(`## ${titolo}`)
  if (inizio < 0) return ''
  const dopo = markdown.indexOf('\n## ', inizio + 3)
  const corpo = markdown.slice(inizio, dopo < 0 ? undefined : dopo)
  // Il titolo di livello 2 è l'intestazione della pagina e l'indice sta a fianco: si parte dalla prima sezione.
  const primaSezione = corpo.indexOf('\n### ')
  return (primaSezione < 0 ? corpo : corpo.slice(primaSezione)).trim()
}

const guide = {
  it: {
    testo: sezione(guidaIt, 'Guida alle funzioni'),
    titolo: 'Guida alle funzioni',
    desc: "Manuale d'uso dell'interfaccia: liste, viste, import, arricchimenti, proposte e amministrazione. Il testo è quello della guida del progetto (docs/user-guide.it.md), aggiornato a ogni rilascio.",
    indiceAria: 'Indice della guida',
    inQuestaPagina: 'In questa pagina',
  },
  en: {
    testo: sezione(guidaEn, 'Feature guide'),
    titolo: 'Feature guide',
    desc: "User manual of the interface: lists, views, import, enrichment, proposals and administration. The text is the project's guide (docs/user-guide.md), updated with every release.",
    indiceAria: 'Guide index',
    inQuestaPagina: 'On this page',
  },
} as const

const indiceDi = (testo: string) =>
  testo
    .split('\n')
    .filter((r) => r.startsWith('### '))
    .map((r) => r.slice(4).trim())

export function GuidaPage() {
  const { locale } = useI18n()
  const g = locale.toLowerCase().startsWith('it') ? guide.it : guide.en
  const guida = g.testo
  const indice = indiceDi(guida)
  return (
    <>
      <PageHeader />
      <Main className='grid gap-6 [&>*]:min-w-0'>
        <PageTitle title={g.titolo} desc={g.desc} />
        <div className='grid gap-8 lg:grid-cols-[15rem_1fr]'>
          <nav
            aria-label={g.indiceAria}
            className='lg:sticky lg:top-6 lg:self-start'
          >
            <p className='mb-2 text-xs font-semibold tracking-wide text-muted-foreground uppercase'>
              {g.inQuestaPagina}
            </p>
            <ul className='grid gap-1 text-sm'>
              {indice.map((v) => (
                <li key={v}>
                  <a
                    href={`#${slug(v)}`}
                    className='text-muted-foreground underline-offset-2 hover:text-foreground hover:underline'
                  >
                    {v}
                  </a>
                </li>
              ))}
            </ul>
          </nav>
          <article className='min-w-0'>
            <Markdown testo={guida} />
          </article>
        </div>
      </Main>
    </>
  )
}

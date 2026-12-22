// Stessa pulizia della ragione sociale del backend (CompanyResolver.NomeCercabile / NomePrimaParola):
// senza forma giuridica, senza «società», e di norma la sola prima parola.

const FORME_GIURIDICHE = new Set([
  'srl',
  'srls',
  'spa',
  'sas',
  'snc',
  'sc',
  'scarl',
  'sapa',
  'gmbh',
  'mbh',
  'ag',
  'kg',
  'ug',
  'bv',
  'nv',
  'ab',
  'as',
  'oy',
  'ltd',
  'limited',
  'plc',
  'llp',
  'inc',
  'incorporated',
  'llc',
  'corp',
  'corporation',
  'co',
  'company',
  'group',
  'holding',
  'holdings',
  'sa',
  'sarl',
  'sl',
  'sau',
  'lda',
  'aps',
])

const QUALIFICHE = new Set([
  'semplificata',
  'semplificato',
  'unipersonale',
  'unipersonal',
  'societa',
  'soc',
])

// Prime parole troppo generiche per identificare da sole un'azienda.
const PRIME_GENERICHE = new Set([
  'studio',
  'azienda',
  'agricola',
  'ditta',
  'impresa',
  'officina',
  'centro',
  'istituto',
  'associazione',
  'cooperativa',
  'fondazione',
  'gruppo',
  'il',
  'la',
  'lo',
  'le',
  'i',
  'gli',
  'di',
  'del',
  'della',
])

function normalizza(nome: string): string[] {
  const testo = nome
    .normalize('NFKD')
    .replace(/\p{M}/gu, '')
    .toLowerCase()
    .replace(/(?<=\b\w)\./gu, '') // «s.r.l.» → «srl»
    .replace(/\([^)]*\)/g, ' ')
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
  const parole = testo.split(' ').filter(Boolean)
  const senzaForma = parole.filter((p) => !FORME_GIURIDICHE.has(p))
  const pulito = senzaForma.filter((p) => !QUALIFICHE.has(p))
  return pulito.length > 0 ? pulito : senzaForma
}

/** Nome senza forma giuridica né «società» («Bianchi Impianti S.r.l.» → «bianchi impianti»). */
export function nomeCercabile(nome: string | null | undefined): string {
  return normalizza(nome ?? '').join(' ')
}

/**
 * Il nome da cercare di solito è la prima parola («ROSSI MARIO COSTRUZIONI S.R.L.» → «rossi»). Se è generica
 * («Studio», «Azienda») si tiene anche la successiva; con una sola parola resta il nome intero.
 */
export function nomePrimaParola(nome: string | null | undefined): string {
  const parole = normalizza(nome ?? '')
  if (parole.length <= 1) return parole.join(' ')
  let prese = 1
  while (
    prese < parole.length &&
    (parole[prese - 1].length < 3 || PRIME_GENERICHE.has(parole[prese - 1]))
  )
    prese++
  const primo = parole.slice(0, prese).join(' ')
  return primo.length >= 3 ? primo : parole.join(' ')
}

// Forme giuridiche da togliere dalla ricerca su Google. Più strette di FORME_GIURIDICHE: «group» e «holding»
// fanno parte del nome con cui l'azienda è conosciuta, quindi restano.
const FORME_DA_TOGLIERE = new Set(
  [
    ...FORME_GIURIDICHE,
    'scrl',
    'sca',
    'srlu',
    'ss',
    'semplificata',
    'semplificato',
    'unipersonale',
    'unipersonal',
  ].filter((f) => !['group', 'holding', 'holdings'].includes(f))
)

function chiaveForma(parola: string): string {
  return parola
    .normalize('NFKD')
    .replace(/\p{M}/gu, '')
    .toLowerCase()
    .replace(/[.,;]/g, '') // «S.r.l.» → «srl»
}

/**
 * Il nome intero senza la forma giuridica, anche puntata («Rossi Mario Costruzioni S.R.L.» → «Rossi Mario Costruzioni»).
 * Maiuscole, accenti e punteggiatura del resto restano come sono; la prima parola non si toglie mai («AS Roma»).
 * Se resterebbe vuoto, il nome com'è.
 */
export function nomeSenzaFormaGiuridica(
  nome: string | null | undefined
): string {
  const originale = (nome ?? '').trim()
  const tenute = originale
    .split(/\s+/)
    .filter(
      (parola, i) => i === 0 || !FORME_DA_TOGLIERE.has(chiaveForma(parola))
    )
  return tenute.join(' ').replace(/[\s,;]+$/, '') || originale
}

/** Indirizzo di «Cerca su Google» per un'azienda: nome intero senza forma giuridica e città, se nota. */
export function urlCercaGoogleAzienda(
  ragioneSociale: string,
  citta?: string | null
): string {
  const nome = nomeSenzaFormaGiuridica(ragioneSociale)
  const query = [nome, (citta ?? '').trim()].filter(Boolean).join(' ')
  return `https://www.google.com/search?q=${encodeURIComponent(query)}`
}

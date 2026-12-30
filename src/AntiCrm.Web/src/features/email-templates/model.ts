export const tipiAzienda = [
  'SystemIntegrator',
  'SoftwareHouse',
  'Consulenza',
  'Agenzia',
  'Rivenditore',
  'Cliente',
  'Altro',
] as const

export type TipoAzienda = (typeof tipiAzienda)[number]

export function isTipoAzienda(
  value: string | null | undefined
): value is TipoAzienda {
  return (
    value !== null &&
    value !== undefined &&
    (tipiAzienda as readonly string[]).includes(value)
  )
}

export type EmailTemplate = {
  id: number
  name: string
  subject: string
  htmlBody: string
  tipoAzienda: TipoAzienda | null
  predefinito: boolean
  attivo: boolean
  version: number
}

export type TemplateDraft = Omit<EmailTemplate, 'id' | 'version'>

export const etichetteTipoAzienda: Record<TipoAzienda, string> = {
  SystemIntegrator: 'System Integrator',
  SoftwareHouse: 'Software House',
  Consulenza: 'Consulenza',
  Agenzia: 'Agenzia',
  Rivenditore: 'Rivenditore',
  Cliente: 'Cliente',
  Altro: 'Altro',
}

/** Formats a contact name with an initial capital for every word. */
export function normalizzaNomePersona(
  value: string | null | undefined
): string {
  if (value === null || value === undefined || value.trim() === '') {
    return value ?? ''
  }

  const testo = value.trim().replace(/\s+/g, ' ')
  let inizioParola = true
  let risultato = ''
  for (const carattere of testo) {
    risultato += inizioParola
      ? carattere.toUpperCase()
      : carattere.toLowerCase()
    inizioParola = [' ', '-', "'", '’'].includes(carattere)
  }
  return risultato
}

/** Replaces the placeholders supported by the Outlook draft contract. */
export function risolviTemplate(
  value: string,
  values: {
    nome?: string | null
    cognome?: string | null
    azienda?: string | null
    email?: string | null
  }
): string {
  const nome = normalizzaNomePersona(values.nome)
  const cognome = normalizzaNomePersona(values.cognome)
  const replacements: Record<string, string> = {
    '{{nome}}': nome,
    '{{cognome}}': cognome,
    '{{azienda}}': values.azienda ?? '',
    '{{email}}': values.email ?? '',
    '{{contact.firstName}}': nome,
    '{{contact.lastName}}': cognome,
    '{{company.name}}': values.azienda ?? '',
  }
  return Object.entries(replacements).reduce(
    (result, [placeholder, replacement]) =>
      result.split(placeholder).join(replacement),
    value
  )
}

export function templatePredefinito(
  templates: EmailTemplate[],
  tipoAzienda: TipoAzienda | null
): EmailTemplate | undefined {
  const attivi = templates.filter((template) => template.attivo)
  const classificato = tipoAzienda
    ? attivi.find(
        (template) =>
          template.tipoAzienda === tipoAzienda && template.predefinito
      )
    : undefined
  const generico = attivi.find(
    (template) => template.tipoAzienda === null && template.predefinito
  )
  const classificatoNonPredefinito = tipoAzienda
    ? attivi.find((template) => template.tipoAzienda === tipoAzienda)
    : undefined
  return classificato ?? classificatoNonPredefinito ?? generico
}

/**
 * Divide un documento HTML completo in testa (fino a `<body ...>`), corpo e coda (da `</body>`).
 * L'editor visuale modifica solo il corpo, così head, stili e contenitori del template restano 1:1.
 * Un frammento senza `<body>` è tutto corpo.
 */
export function dividiDocumento(html: string): {
  testa: string
  corpo: string
  coda: string
} {
  const m = /^([\s\S]*?<body\b[^>]*>)([\s\S]*?)(<\/body>[\s\S]*)$/i.exec(html)
  return m
    ? { testa: m[1], corpo: m[2], coda: m[3] }
    : { testa: '', corpo: html, coda: '' }
}

/** Chiave del gruppo «aziende senza Tipo azienda» nell'elenco delle bozze Outlook (stessa del server). */
export const chiaveSenzaTipo = '_nessuno'

/** Etichetta leggibile di un tipo azienda arrivato come stringa dal server. */
export function etichettaTipoGruppo(tipo: string): string {
  return isTipoAzienda(tipo) ? etichetteTipoAzienda[tipo] : tipo
}

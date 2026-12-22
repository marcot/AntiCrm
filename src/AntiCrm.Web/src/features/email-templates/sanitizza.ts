import DOMPurify from 'dompurify'

/** Rende innocuo l'HTML salvato prima di scriverlo in un elemento della pagina (script, gestori on*, javascript:). */
export function sanitizzaHtml(html: string): string {
  return DOMPurify.sanitize(html, { USE_PROFILES: { html: true } })
}

/** Solo http(s) e mailto: possono diventare un link inserito dall'editor. */
export function urlLinkConsentito(url: string): boolean {
  return /^(https?:\/\/|mailto:)/i.test(url.trim())
}

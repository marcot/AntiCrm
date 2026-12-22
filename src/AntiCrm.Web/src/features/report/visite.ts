// Ultimo accesso ai report: preferenza per utente, vive nel browser (non è dato di business).
const PREFISSO = 'anticrm.report.visite'

function chiave(utente: string | undefined) {
  return `${PREFISSO}.${utente ?? 'anonimo'}`
}

export function leggiVisite(utente: string | undefined): Record<string, number> {
  try {
    const grezzo = localStorage.getItem(chiave(utente))
    const dati = grezzo ? JSON.parse(grezzo) : {}
    return dati && typeof dati === 'object' ? dati : {}
  } catch {
    return {}
  }
}

export function registraVisita(utente: string | undefined, reportId: number) {
  try {
    const visite = leggiVisite(utente)
    visite[String(reportId)] = Date.now()
    localStorage.setItem(chiave(utente), JSON.stringify(visite))
  } catch {
    // Storage negato: l'ordinamento ripiega sull'ultimo aggiornamento.
  }
}

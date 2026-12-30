// Modulo di iscrizione alla beta. JavaScript puro: nessuna libreria, nessun cookie, nessun tracciamento.
// La domanda anti-bot arriva dal server (GET /api/beta/sfida) ed è firmata: qui si mostra e si rimanda con la risposta.

type Campi = 'nome' | 'email' | 'risposta' | 'consenso'
type Errori = Partial<Record<Campi, string>>

const form = document.querySelector<HTMLFormElement>('#beta')
if (form) iniziaModulo(form)

function iniziaModulo(form: HTMLFormElement) {
  const el = <T extends HTMLElement>(id: string) => form.querySelector<T>(`#${id}`)!
  const nome = el<HTMLInputElement>('beta-nome')
  const email = el<HTMLInputElement>('beta-email')
  const risposta = el<HTMLInputElement>('beta-risposta')
  const consenso = el<HTMLInputElement>('beta-consenso')
  const trappola = el<HTMLInputElement>('beta-sito')
  const domanda = el<HTMLElement>('beta-domanda')
  const avviso = el<HTMLElement>('beta-avviso')
  const invia = el<HTMLButtonElement>('beta-invia')
  const campi: Record<Campi, HTMLInputElement> = { nome, email, risposta, consenso }
  let token = ''
  let inInvio = false

  const ICONA =
    '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><circle cx="8" cy="8" r="6.5"/><path d="M8 4.5v4M8 11v.01" stroke-linecap="round"/></svg>'

  function mostraErrore(campo: Campi, testo?: string) {
    const p = el<HTMLElement>(`beta-${campo}-errore`)
    const input = campi[campo]
    if (!testo) {
      p.hidden = true
      p.textContent = ''
      input.removeAttribute('aria-invalid')
      return
    }
    p.innerHTML = ICONA
    const span = document.createElement('span')
    span.textContent = testo
    p.append(span)
    p.hidden = false
    input.setAttribute('aria-invalid', 'true')
  }

  function mostraAvviso(testo?: string) {
    avviso.hidden = !testo
    avviso.textContent = testo ?? ''
  }

  async function caricaDomanda() {
    risposta.value = ''
    token = ''
    domanda.textContent = 'Una domanda veloce…'
    try {
      const r = await fetch('/api/beta/sfida', { headers: { Accept: 'application/json' } })
      if (!r.ok) throw new Error(String(r.status))
      const d = (await r.json()) as { token: string; domanda: string }
      token = d.token
      domanda.textContent = d.domanda
    } catch {
      domanda.textContent = 'La domanda non è disponibile.'
      mostraAvviso('Non riusciamo a preparare il modulo. Ricarica la pagina tra un istante.')
    }
  }

  const FORMATO_EMAIL = /^[^\s@<>]+@[^\s@<>]+\.[A-Za-z]{2,}$/

  function valida(): Errori {
    const e: Errori = {}
    const n = nome.value.trim().replace(/\s+/g, ' ')
    if (n.length < 2) e.nome = 'Scrivi il tuo nome (almeno 2 caratteri)'
    else if (n.length > 80) e.nome = 'Il nome è troppo lungo (massimo 80 caratteri)'
    else if (/[<>]/.test(n)) e.nome = 'Il nome contiene caratteri non validi'
    const m = email.value.trim()
    if (!m) e.email = 'Scrivi la tua email'
    else if (m.length > 254 || !FORMATO_EMAIL.test(m)) e.email = 'L’indirizzo email non sembra valido: controlla che sia del tipo nome@azienda.it'
    if (!/^\d{1,3}$/.test(risposta.value.trim())) e.risposta = 'Scrivi il risultato in cifre'
    if (!consenso.checked) e.consenso = 'Per iscriverti serve il consenso'
    return e
  }

  function applica(errori: Errori): boolean {
    let primo: HTMLInputElement | null = null
    for (const c of ['nome', 'email', 'risposta', 'consenso'] as const) {
      mostraErrore(c, errori[c])
      if (errori[c] && !primo) primo = campi[c]
    }
    primo?.focus()
    return primo === null
  }

  // Si corregge un campo: il suo errore sparisce subito, senza aspettare un nuovo invio.
  for (const c of ['nome', 'email', 'risposta', 'consenso'] as const) {
    campi[c].addEventListener('input', () => mostraErrore(c))
    campi[c].addEventListener('change', () => mostraErrore(c))
  }

  form.addEventListener('submit', async (ev) => {
    ev.preventDefault()
    if (inInvio) return
    mostraAvviso()
    if (!applica(valida())) return
    if (!token) {
      mostraAvviso('Il modulo non è pronto: ricarica la pagina e riprova.')
      return
    }
    inInvio = true
    invia.disabled = true
    invia.textContent = 'Invio in corso…'
    try {
      const r = await fetch('/api/beta', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({
          nome: nome.value,
          email: email.value,
          consenso: consenso.checked,
          token,
          risposta: risposta.value.trim(),
          sito: trappola.value,
        }),
      })
      if (r.status === 201) return grazie(nome.value.trim().replace(/\s+/g, ' '), email.value.trim())
      if (r.status === 429) return mostraAvviso('Troppe richieste in poco tempo: riprova tra un po’.')
      if (r.status === 503) return mostraAvviso('Le iscrizioni alla beta sono chiuse al momento.')
      if (r.status === 400) {
        const d = (await r.json().catch(() => ({}))) as { message?: string; errors?: Record<string, string[]> }
        const errori: Errori = {}
        for (const c of ['nome', 'email', 'risposta', 'consenso'] as const) if (d.errors?.[c]?.[0]) errori[c] = d.errors[c][0]
        if (errori.risposta) await caricaDomanda()
        if (Object.keys(errori).length === 0) mostraAvviso(d.message ?? 'Controlla i dati inseriti e riprova.')
        else applica(errori)
        return
      }
      mostraAvviso('Qualcosa non ha funzionato. Riprova tra un istante.')
    } catch {
      mostraAvviso('Non riusciamo a contattare il server. Controlla la connessione e riprova.')
    } finally {
      inInvio = false
      invia.disabled = false
      invia.textContent = 'Iscrivimi alla beta'
    }
  })

  function grazie(n: string, m: string) {
    const fatto = document.createElement('div')
    fatto.className = 'fatto'
    fatto.tabIndex = -1
    fatto.setAttribute('role', 'status')
    const h = document.createElement('h2')
    h.textContent = `Grazie, ${n.split(' ')[0]}.`
    const p1 = document.createElement('p')
    p1.textContent = 'Abbiamo registrato la tua iscrizione alla beta.'
    const p2 = document.createElement('p')
    p2.textContent = `Ti scriveremo a ${m} quando la beta si apre.`
    fatto.append(h, p1, p2)
    form.replaceChildren(fatto)
    fatto.focus()
  }

  void caricaDomanda()
}
